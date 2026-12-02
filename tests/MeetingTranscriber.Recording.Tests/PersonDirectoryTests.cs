using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.Recording.Tests;

public class PersonDirectoryTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-09-25T09:00:00.000Z");

    [Fact]
    public void Correcting_a_name_reaches_every_transcript_their_voice_is_on()
    {
        using var corpus = new TemporaryCorpus();
        var first = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var firstLabel);
        var second = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var secondLabel);
        var untouched = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);

        Guid somebody;
        string untouchedTranscriptShaBefore;
        string untouchedResponseShaBefore;
        string untouchedTextBefore;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            somebody = human.Add("Renata").Id;
            human.Assign(first, firstLabel, context.People.Single(person => person.Id == somebody));
            human.Assign(second, secondLabel, context.People.Single(person => person.Id == somebody));

            var response = context.Artifacts.Single(
                artifact => artifact.MeetingId == untouched && artifact.Kind == ArtifactKind.DeepgramResponse);
            var transcript = context.Artifacts.Single(
                artifact => artifact.MeetingId == untouched && artifact.Kind == ArtifactKind.Transcript);
            untouchedResponseShaBefore = CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, response.RelativePath));
            untouchedTranscriptShaBefore = transcript.Sha256;
            untouchedTextBefore = context.Utterances
                .Where(turn => turn.MeetingId == untouched)
                .OrderBy(turn => turn.Ordinal)
                .Select(turn => turn.Text)
                .First();
        }

        Person person;
        using (var context = corpus.OpenMigrated())
        {
            person = context.People.Single(row => row.Id == somebody);
        }

        var renamed = new PersonDirectory(TimeProvider.System).Rename(corpus.Root, person, "Renata Corregida");
        renamed.ShouldNotBeNull();

        using var reading = corpus.OpenMigrated();
        Transcript(reading, corpus.Root, first).ShouldContain("## Renata Corregida");
        Transcript(reading, corpus.Root, second).ShouldContain("## Renata Corregida");

        var untouchedResponse = reading.Artifacts.Single(
            artifact => artifact.MeetingId == untouched && artifact.Kind == ArtifactKind.DeepgramResponse);
        var untouchedTranscript = reading.Artifacts.Single(
            artifact => artifact.MeetingId == untouched && artifact.Kind == ArtifactKind.Transcript);
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, untouchedResponse.RelativePath))
            .ShouldBe(untouchedResponseShaBefore);
        untouchedTranscript.Sha256.ShouldBe(untouchedTranscriptShaBefore);
        reading.Utterances
            .Where(turn => turn.MeetingId == untouched)
            .OrderBy(turn => turn.Ordinal)
            .Select(turn => turn.Text)
            .First()
            .ShouldBe(untouchedTextBefore);
    }

    [Fact]
    public void A_render_that_is_refused_leaves_the_rename_standing_and_names_the_meeting()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);
        Guid somebody;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            somebody = human.Add("Renata").Id;
            human.Assign(meeting, label, context.People.Single(row => row.Id == somebody));

            var response = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse);
            File.Delete(CorpusFiles.Locate(corpus.Root, response.RelativePath).FullName);
        }

        Person person;
        using (var context = corpus.OpenMigrated())
        {
            person = context.People.Single(row => row.Id == somebody);
        }

        var thrown = Should.Throw<RenderException>(
            () => new PersonDirectory(TimeProvider.System).Rename(corpus.Root, person, "Renata Corregida"));
        thrown.Message.ShouldContain(meeting.ToString());
        thrown.Meetings.ShouldBe([meeting]);

        using var reading = corpus.OpenMigrated();
        reading.People.Single(row => row.Id == somebody).DisplayName.ShouldBe("Renata Corregida");
    }

    [Fact]
    public void Correcting_a_name_lets_go_of_the_lock_between_one_meeting_and_the_next()
    {
        using var corpus = new TemporaryCorpus();
        var failing = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var failingLabel);
        var succeeding = ARenderedVoiceMeeting.RenderedIn(
            corpus, When + Duration.FromSeconds(60), out var succeedingLabel);
        Guid somebody;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            somebody = human.Add("Renata").Id;
            human.Assign(failing, failingLabel, context.People.Single(row => row.Id == somebody));
            human.Assign(succeeding, succeedingLabel, context.People.Single(row => row.Id == somebody));

            var response = context.Artifacts.Single(
                artifact => artifact.MeetingId == failing && artifact.Kind == ArtifactKind.DeepgramResponse);
            File.Delete(CorpusFiles.Locate(corpus.Root, response.RelativePath).FullName);
        }

        Person person;
        using (var context = corpus.OpenMigrated())
        {
            person = context.People.Single(row => row.Id == somebody);
        }

        var thrown = Should.Throw<RenderException>(
            () => new PersonDirectory(TimeProvider.System).Rename(corpus.Root, person, "Renata Corregida"));
        thrown.Message.ShouldContain(failing.ToString());
        thrown.Message.ShouldNotContain(succeeding.ToString());

        using var reading = corpus.OpenMigrated();
        reading.People.Single(row => row.Id == somebody).DisplayName.ShouldBe("Renata Corregida");
        Transcript(reading, corpus.Root, succeeding).ShouldContain("## Renata Corregida");
    }

    [Fact]
    public void A_person_this_corpus_no_longer_holds_is_answered_with_nothing()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);
        Guid somebodyId;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            var somebody = human.Add("Renata");
            somebodyId = somebody.Id;
            human.Assign(meeting, label, somebody);
            context.People.Remove(context.People.Single(row => row.Id == somebodyId));
            context.SpeakerAssignments.RemoveRange(
                context.SpeakerAssignments.Where(row => row.PersonId == somebodyId));
            context.SaveChanges();
        }

        var gone = new Person { Id = somebodyId, DisplayName = "Renata" };

        new PersonDirectory(TimeProvider.System).Rename(corpus.Root, gone, "Renata Corregida")
            .ShouldBeNull();
    }

    [Fact]
    public void Renaming_somebody_named_on_a_meeting_with_no_transcript_renders_nothing_there()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);
        Guid somebodyId;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            var somebody = human.Add("Renata");
            somebodyId = somebody.Id;
            human.Assign(meeting, label, somebody);

            context.Add(new Artifact
            {
                Id = Guid.NewGuid(),
                MeetingId = meeting,
                Kind = ArtifactKind.Audio,
                Origin = ArtifactKind.Audio.OriginOf(),
                RelativePath = CorpusFiles.PathFor(meeting, "audio.wav"),
                ByteSize = 4,
                Sha256 = new string('a', 64),
                ConfirmedAt = When,
            });
            context.SaveChanges();

            new MeetingRemoval(context, When).Remove(meeting, MeetingPart.Transcript);
        }

        Person person;
        using (var context = corpus.OpenMigrated())
        {
            context.SpeakerAssignments.Count(row => row.MeetingId == meeting).ShouldBe(1);
            person = context.People.Single(row => row.Id == somebodyId);
        }

        new PersonDirectory(TimeProvider.System).Rename(corpus.Root, person, "Renata Corregida")
            .ShouldNotBeNull();

        using var reading = corpus.OpenMigrated();
        reading.People.Single(row => row.Id == somebodyId).DisplayName.ShouldBe("Renata Corregida");
        reading.Utterances.Any(turn => turn.MeetingId == meeting).ShouldBeFalse();
    }

    [Fact]
    public void Deleting_somebody_takes_their_name_off_every_transcript_and_never_deletes_me()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);
        Person somebody;
        Person me;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            somebody = human.Add("Renata");
            human.Assign(meeting, label, somebody);
            me = new PersonRepository(context, TimeProvider.System).SetMe("Yo");
        }

        Rerenderer.Each(corpus.Root, [meeting], When).NotRendered.ShouldBeEmpty();

        using (var context = corpus.OpenMigrated())
        {
            Transcript(context, corpus.Root, meeting).ShouldContain("## Renata");
        }

        var directory = new PersonDirectory(TimeProvider.System);
        Should.Throw<InvalidOperationException>(() => directory.Delete(corpus.Root, me));
        directory.Delete(corpus.Root, somebody).ShouldBeTrue();

        using var reading = corpus.OpenMigrated();
        reading.People.Select(row => row.Id).ShouldBe([me.Id]);
        reading.SpeakerAssignments.Any(row => row.PersonId == somebody.Id).ShouldBeFalse();
        Transcript(reading, corpus.Root, meeting).ShouldNotContain("Renata");
    }

    private static string Transcript(CorpusDbContext context, DirectoryInfo root, Guid meeting)
    {
        var transcript = context.Artifacts.Single(
            artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.Transcript);

        return File.ReadAllText(CorpusFiles.Locate(root, transcript.RelativePath).FullName);
    }
}
