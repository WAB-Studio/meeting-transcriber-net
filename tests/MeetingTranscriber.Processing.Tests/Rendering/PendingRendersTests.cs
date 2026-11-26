using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Processing.Tests.Rendering;

public class PendingRendersTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_meeting_whose_transcription_arrived_gets_its_files_without_being_asked()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBe([meeting]);
        caught.CouldNotRender.ShouldBeEmpty();

        using var context = corpus.Open();
        Files(context, meeting).ShouldBe([ArtifactKind.Transcript, ArtifactKind.Utterances], ignoreOrder: true);
        context.Utterances.Count(turn => turn.MeetingId == meeting).ShouldBeGreaterThan(0);

        foreach (var file in context.Artifacts.Where(artifact => artifact.MeetingId == meeting).ToArray())
        {
            CorpusFiles.Locate(corpus.Root, file.RelativePath).Exists.ShouldBeTrue();
        }
    }

    [Fact]
    public void Catching_up_again_renders_nothing_and_leaves_the_same_files()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);

        PendingRenders.RenderAll(corpus.Root, TimeProvider.System);
        var first = Rendered(corpus, meeting);

        var again = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        again.Rendered.ShouldBeEmpty();
        again.CouldNotRender.ShouldBeEmpty();
        Rendered(corpus, meeting).ShouldBe(first);
    }

    [Fact]
    public void A_meeting_whose_transcription_has_not_arrived_is_not_owed_a_render()
    {
        using var corpus = new TemporaryCorpus();

        using (var context = corpus.OpenMigrated())
        {
            Meeting(context, SourceProfile.Multichannel);
        }

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBeEmpty();
        caught.CouldNotRender.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_on_its_way_out_is_left_alone()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);

        using (var context = corpus.Open())
        {
            var leaving = context.Meetings.Single(row => row.Id == meeting);
            leaving.LifecycleState = LifecycleState.Deleting;
            leaving.DeletedAt = When;
            context.SaveChanges();
        }

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBeEmpty();

        caught.CouldNotRender.ShouldBeEmpty();

        using var reopened = corpus.Open();
        Files(reopened, meeting).ShouldNotContain(ArtifactKind.Transcript);
    }

    [Fact]
    public void A_meeting_whose_files_cannot_be_written_does_not_starve_a_newer_one()
    {
        using var corpus = new TemporaryCorpus();
        var blocked = Transcribed(corpus, DeepgramFixtures.TwoChannelShort, When);
        var newer = Transcribed(
            corpus, DeepgramFixtures.TwoChannelOneVoiceMe, When + Duration.FromMilliseconds(3_600_000));

        Directory.CreateDirectory(
            CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(blocked, "transcript.md")).FullName);

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBe([newer]);
        caught.CouldNotRender.ShouldHaveSingleItem().ShouldContain(blocked.ToString());

        using var context = corpus.Open();
        Files(context, newer).ShouldBe([ArtifactKind.Transcript, ArtifactKind.Utterances], ignoreOrder: true);

        Files(context, blocked).ShouldBeEmpty();
        context.Utterances.Count(turn => turn.MeetingId == blocked).ShouldBe(0);
    }

    [Fact]
    public void A_response_the_parser_cannot_read_does_not_starve_a_newer_meeting()
    {
        using var corpus = new TemporaryCorpus();
        var truncated = Filed(corpus, SourceProfile.Multichannel, When, stream =>
        {
            using var response = File.OpenRead(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort));
            var head = new byte[4096];
            response.ReadExactly(head);
            stream.Write(head);
        });
        var newer = Transcribed(
            corpus, DeepgramFixtures.TwoChannelOneVoiceMe, When + Duration.FromMilliseconds(3_600_000));

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBe([newer]);

        var line = caught.CouldNotRender.ShouldHaveSingleItem();
        line.ShouldContain(truncated.ToString());
        line.ShouldContain("stops early");

        using var context = corpus.Open();
        Files(context, newer).ShouldBe([ArtifactKind.Transcript, ArtifactKind.Utterances], ignoreOrder: true);
        Files(context, truncated).ShouldBeEmpty();
    }

    [Fact]
    public void A_response_that_disagrees_with_its_profile_does_not_starve_a_newer_meeting()
    {
        using var corpus = new TemporaryCorpus();
        var mismatched = Filed(corpus, SourceProfile.Multichannel, When, stream =>
        {
            using var response = File.OpenRead(DeepgramFixtures.PathOf(DeepgramFixtures.SingleTrackDiarized));
            response.CopyTo(stream);
        });
        var newer = Transcribed(
            corpus, DeepgramFixtures.TwoChannelOneVoiceMe, When + Duration.FromMilliseconds(3_600_000));

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBe([newer]);

        var line = caught.CouldNotRender.ShouldHaveSingleItem();
        line.ShouldContain(mismatched.ToString());
        line.ShouldContain("needs 2 channel(s), got 1");

        using var context = corpus.Open();
        Files(context, newer).ShouldBe([ArtifactKind.Transcript, ArtifactKind.Utterances], ignoreOrder: true);
        Files(context, mismatched).ShouldBeEmpty();
    }

    [Fact]
    public void A_refusal_no_list_would_have_carried_comes_back_as_an_answer()
    {
        using var corpus = new TemporaryCorpus();
        Transcribed(corpus);

        var caught = PendingRenders.RenderAll(corpus.Root, new BrokenClock());

        caught.Rendered.ShouldBeEmpty();
        caught.CouldNotRender.ShouldHaveSingleItem().ShouldContain("no clock here");
    }

    [Fact]
    public void A_meeting_whose_response_is_gone_is_named_and_stops_nothing_else()
    {
        using var corpus = new TemporaryCorpus();
        var lost = Transcribed(corpus, DeepgramFixtures.TwoChannelShort, When);
        var whole = Transcribed(corpus, DeepgramFixtures.TwoChannelOneVoiceMe, When + Duration.FromMilliseconds(3_600_000));

        using (var context = corpus.Open())
        {
            var response = context.Artifacts.Single(artifact =>
                artifact.MeetingId == lost && artifact.Kind == ArtifactKind.DeepgramResponse);
            CorpusFiles.Locate(corpus.Root, response.RelativePath).Delete();
        }

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBe([whole]);
        caught.CouldNotRender.ShouldHaveSingleItem().ShouldContain(lost.ToString());
    }

    [Fact]
    public void A_meeting_still_showing_a_name_somebody_corrected_is_rendered_again()
    {
        var start = new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero);
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);

        string label;
        Person renata;
        using (var context = corpus.Open())
        {
            MeetingRenderer.Render(context, meeting, UtcTimestamp.From(start));
            label = context.Utterances
                .Where(turn => turn.MeetingId == meeting)
                .OrderBy(turn => turn.Ordinal)
                .First()
                .SpeakerLabel;
        }

        using (var context = corpus.Open())
        {
            var human = new TestCorpusEditor(context, UtcTimestamp.From(start.AddMinutes(30)));
            renata = human.Add("Renata");
            human.Assign(meeting, label, renata);
        }

        PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(1))).Rendered.ShouldBe([meeting]);
        Rendered(corpus, meeting).ShouldContain(text => text.Contains("Renata", StringComparison.Ordinal));

        using (var context = corpus.Open())
        {
            new TestCorpusEditor(context, UtcTimestamp.From(start.AddHours(2))).Rename(renata, "Renata Corregida");
        }

        var caught = PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(3)));
        caught.Rendered.ShouldBe([meeting]);
        caught.CouldNotRender.ShouldBeEmpty();
        Rendered(corpus, meeting).ShouldContain(text => text.Contains("Renata Corregida", StringComparison.Ordinal));

        var again = PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(4)));
        again.Rendered.ShouldBeEmpty();
        again.CouldNotRender.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_written_before_a_correction_that_reaches_it_is_rendered_again()
    {
        var start = new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero);
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);
        var word = RenderedAt(corpus, meeting, start);

        using (var context = corpus.Open())
        {
            new TestCorpusEditor(context, UtcTimestamp.From(start.AddMinutes(30)))
                .Correct(word, "Corregida", TerminologyMatchMode.IgnoreCase);
        }

        var caught = PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(1)));

        caught.Rendered.ShouldBe([meeting]);
        caught.CouldNotRender.ShouldBeEmpty();
        Rendered(corpus, meeting).ShouldAllBe(text => text.Contains("Corregida", StringComparison.Ordinal));
    }

    [Fact]
    public void A_correction_that_reaches_no_word_of_a_meeting_owes_it_nothing()
    {
        var start = new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero);
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);
        RenderedAt(corpus, meeting, start);

        using (var context = corpus.Open())
        {
            new TestCorpusEditor(context, UtcTimestamp.From(start.AddMinutes(30)))
                .Correct("zzzquux", "Corregida", TerminologyMatchMode.IgnoreCase);
        }

        PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(1))).Rendered.ShouldBeEmpty();
    }

    [Fact]
    public void A_correction_under_another_node_owes_a_meeting_nothing()
    {
        var start = new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero);
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);
        var word = RenderedAt(corpus, meeting, start);

        using (var context = corpus.Open())
        {
            var human = new TestCorpusEditor(context, UtcTimestamp.From(start.AddMinutes(30)));
            var elsewhere = human.Root(NodeKind.Organization, "Otra");
            human.Correct(word, "Corregida", TerminologyMatchMode.IgnoreCase, elsewhere);
        }

        PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(1))).Rendered.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_whose_title_alone_says_the_word_is_rendered_again()
    {
        var start = new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero);
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);

        using (var context = corpus.Open())
        {
            context.Meetings.Single(row => row.Id == meeting).Title = "Reunion zorvexal";
            context.SaveChanges();
            MeetingRenderer.Render(context, meeting, UtcTimestamp.From(start));
        }

        using (var context = corpus.Open())
        {
            new TestCorpusEditor(context, UtcTimestamp.From(start.AddMinutes(30)))
                .Correct("zorvexal", "Corregida", TerminologyMatchMode.IgnoreCase);
        }

        var caught = PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(1)));

        caught.Rendered.ShouldBe([meeting]);

        using var reading = corpus.Open();
        var transcript = reading.Artifacts.Single(
            artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.Transcript);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, transcript.RelativePath).FullName)
            .ShouldContain("title: \"Reunion Corregida\"");
    }

    [Fact]
    public void A_corpus_with_no_correction_newer_than_its_transcripts_owes_nothing()
    {
        var start = new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero);
        using var corpus = new TemporaryCorpus();
        var meeting = Transcribed(corpus);

        string word;
        using (var context = corpus.Open())
        {
            MeetingRenderer.Render(context, meeting, UtcTimestamp.From(start.AddHours(1)));
            word = Spellings.WordsOf(context.Utterances
                .Where(turn => turn.MeetingId == meeting)
                .OrderBy(turn => turn.Ordinal)
                .Select(turn => turn.Text)
                .First())[0].ToLowerInvariant();
        }

        using (var context = corpus.Open())
        {
            new TestCorpusEditor(context, UtcTimestamp.From(start.AddMinutes(30)))
                .Correct(word, "Corregida", TerminologyMatchMode.IgnoreCase);
        }

        PendingRenders.RenderAll(corpus.Root, new AClock(start.AddHours(2))).Rendered.ShouldBeEmpty();
    }

    private static string RenderedAt(TemporaryCorpus corpus, Guid meeting, DateTimeOffset start)
    {
        using var context = corpus.Open();
        MeetingRenderer.Render(context, meeting, UtcTimestamp.From(start));

        return Spellings.WordsOf(context.Utterances
            .Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .Select(turn => turn.Text)
            .First())[0].ToLowerInvariant();
    }

    private sealed class AClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void A_folder_with_no_corpus_in_it_does_not_get_one()
    {
        using var corpus = new TemporaryCorpus();

        var caught = PendingRenders.RenderAll(corpus.Root, TimeProvider.System);

        caught.Rendered.ShouldBeEmpty();
        caught.CouldNotRender.ShouldBeEmpty();
        File.Exists(corpus.DatabasePath).ShouldBeFalse();
    }

    private static string[] Rendered(TemporaryCorpus corpus, Guid meeting)
    {
        using var context = corpus.Open();
        var paths = context.Artifacts
            .Where(artifact => artifact.MeetingId == meeting
                && (artifact.Kind == ArtifactKind.Transcript || artifact.Kind == ArtifactKind.Utterances))
            .OrderBy(artifact => artifact.Kind)
            .Select(artifact => artifact.RelativePath)
            .ToArray();

        paths.Length.ShouldBe(2);
        return [.. paths.Select(path => File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName))];
    }

    private static ArtifactKind[] Files(CorpusDbContext context, Guid meeting) => context.Artifacts
        .Where(artifact => artifact.MeetingId == meeting && artifact.Kind != ArtifactKind.DeepgramResponse)
        .Select(artifact => artifact.Kind)
        .ToArray();

    private static Guid Transcribed(
        TemporaryCorpus corpus,
        string fixture = DeepgramFixtures.TwoChannelOneVoiceMe,
        UtcTimestamp? startedAt = null) =>
        Filed(corpus, DeepgramFixtures.ProfileOf(fixture), startedAt ?? When, stream =>
        {
            using var response = File.OpenRead(DeepgramFixtures.PathOf(fixture));
            response.CopyTo(stream);
        });

    private static Guid Filed(
        TemporaryCorpus corpus,
        SourceProfile profile,
        UtcTimestamp startedAt,
        Action<Stream> response)
    {
        using var context = corpus.OpenMigrated();
        var meeting = Meeting(context, profile, startedAt);

        DurableArtifact.Write(
            context,
            meeting,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meeting, "deepgram.json"),
            When,
            response);

        return meeting;
    }

    private sealed class BrokenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            throw new NotSupportedException("There is no clock here.");
    }

    private static Guid Meeting(CorpusDbContext context, SourceProfile profile, UtcTimestamp? startedAt = null)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            StartedAt = startedAt ?? When,
            SourceProfile = profile,
            Language = "es",
            CreatedAt = When,
            UpdatedAt = When,
        };

        context.Meetings.Add(meeting);
        context.SaveChanges();
        return meeting.Id;
    }
}
