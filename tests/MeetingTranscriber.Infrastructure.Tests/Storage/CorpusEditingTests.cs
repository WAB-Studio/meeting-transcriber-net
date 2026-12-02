using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusEditingTests
{
    [Fact]
    public void Renaming_a_meeting_leaves_its_card_saying_the_new_title()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingId;
        string card;

        using (var context = corpus.OpenMigrated())
        {
            var fixture = new CorpusEditingFixture(context, corpus.Root);
            var meeting = fixture.Meeting("la daily");
            meetingId = meeting.Id;
            var filed = MeetingManifest.Write(context, meeting.Id, CorpusEditingFixture.Now);
            MeetingManifest.Read(CorpusFiles.Locate(corpus.Root, filed.RelativePath))!.Title.ShouldBe("la daily");

            fixture.Editor.Rename(meeting, "la daily del equipo");

            var manifest = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.Manifest);
            manifest.Id.ShouldBe(filed.Id);
            manifest.Origin.ShouldBe(ArtifactOrigin.Source);
            card = CorpusFiles.Locate(corpus.Root, manifest.RelativePath).FullName;
        }

        var recovered = MeetingManifest.Read(new FileInfo(card))!;

        recovered.MeetingId.ShouldBe(meetingId);
        recovered.Title.ShouldBe("la daily del equipo");
    }

    [Fact]
    public void A_rename_whose_card_cannot_be_written_does_not_happen_at_all()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var meeting = fixture.Meeting("la daily");
        var filed = MeetingManifest.Write(context, meeting.Id, CorpusEditingFixture.Now);

        var card = CorpusFiles.Locate(corpus.Root, filed.RelativePath);
        card.Delete();
        Directory.CreateDirectory(card.FullName);

        Should.Throw<UnauthorizedAccessException>(() =>
            fixture.Editor.Rename(meeting, "la daily del equipo"));

        context.Meetings.AsNoTracking().Single().Title.ShouldBe("la daily");
    }

    [Fact]
    public void Nobody_is_using_this_install_until_somebody_says()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        human.Add("Ada");

        human.Me().ShouldBeNull();
    }

    [Fact]
    public void Answering_who_is_using_this_install_names_them_and_keeps_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        human.SetMe("Ada");

        human.Me()!.DisplayName.ShouldBe("Ada");
        context.People.Single().IsMe.ShouldBeTrue();
    }

    [Fact]
    public void The_answer_is_kept_without_the_spaces_around_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        human.SetMe("  Ada Lovelace  ").DisplayName.ShouldBe("Ada Lovelace");
    }

    [Fact]
    public void A_corpus_naming_two_users_names_nobody()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        Both(context, human);

        human.Me().ShouldBeNull();
    }

    [Fact]
    public void Answering_a_corpus_that_names_two_users_leaves_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        Both(context, human);
        human.SetMe("Ada Lovelace");

        context.People.Count(person => person.IsMe).ShouldBe(1);
        human.Me()!.DisplayName.ShouldBe("Ada Lovelace");
    }

    private static void Both(CorpusDbContext context, TestCorpusEditor human)
    {
        foreach (var person in new[] { human.Add("Ada"), human.Add("Jo") })
        {
            person.IsMe = true;
        }

        context.SaveChanges();
    }

    [Fact]
    public void Answering_again_corrects_the_same_person_rather_than_naming_a_second()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("la daily");
        var first = human.SetMe("Adam");
        human.Assign(meeting.Id, "ch1:speaker_0", first, SpeakerAssignmentSource.Channel);

        var corrected = human.SetMe("Ada");

        corrected.Id.ShouldBe(first.Id);
        context.People.Count().ShouldBe(1);
        context.SpeakerAssignments.Single().PersonId.ShouldBe(first.Id);
        human.Me()!.DisplayName.ShouldBe("Ada");
    }

    [Fact]
    public void The_microphone_catching_one_voice_settles_it_on_whoever_is_using_this_install()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("la daily");
        var ada = human.SetMe("Ada");

        var settled = human.AssignMicrophone(meeting.Id, SourceProfile.Multichannel, Heard);

        settled!.SpeakerLabel.ShouldBe("ch1:speaker_0");
        settled.PersonId.ShouldBe(ada.Id);
        settled.AssignedBy.ShouldBe(SpeakerAssignmentSource.Channel);

        context.SpeakerAssignments.Select(assignment => assignment.SpeakerLabel)
            .ToArray()
            .ShouldBe(["ch1:speaker_0"]);
    }

    [Fact]
    public void The_microphone_settles_nothing_while_nobody_has_said_who_is_using_this_install()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("la daily");
        human.Add("Ada");

        human.AssignMicrophone(meeting.Id, SourceProfile.Multichannel, Heard).ShouldBeNull();
        context.SpeakerAssignments.ShouldBeEmpty();
    }

    [Fact]
    public void The_microphone_catching_two_voices_settles_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("la de a tres");
        human.SetMe("Ada");

        var shared = Heard.Append(Said(AudioChannel.Microphone, "ch1:speaker_1", "y yo tambien"));

        human.AssignMicrophone(meeting.Id, SourceProfile.Multichannel, shared).ShouldBeNull();
        context.SpeakerAssignments.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_recorded_as_one_track_settles_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("una importada");
        human.SetMe("Ada");

        var track = new[] { Said(channel: null, "speaker_0", "hola") };

        human.AssignMicrophone(meeting.Id, SourceProfile.Diarize, track).ShouldBeNull();
        context.SpeakerAssignments.ShouldBeEmpty();
    }

    [Fact]
    public void What_the_microphone_settles_never_overwrites_what_a_person_resolved()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("la daily");
        human.SetMe("Ada");
        var jo = human.Add("Jo");
        human.Assign(meeting.Id, "ch1:speaker_0", jo);

        human.AssignMicrophone(meeting.Id, SourceProfile.Multichannel, Heard);

        var assignment = context.SpeakerAssignments.Single();
        assignment.PersonId.ShouldBe(jo.Id);
        assignment.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
    }

    private static IEnumerable<SpeechSegment> Heard =>
    [
        Said(AudioChannel.Microphone, "ch1:speaker_0", "arranco yo"),
        Said(AudioChannel.Loopback, "ch0:speaker_0", "dale"),
    ];

    private static SpeechSegment Said(AudioChannel? channel, string label, string text) =>
        new(Duration.Zero, Duration.FromMilliseconds(1_000), channel, label, text);

    [Fact]
    public void A_label_the_recording_settled_does_not_overwrite_one_a_person_resolved()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("una reunion");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Assign(meeting.Id, "ch1:speaker_0", ada);
        human.Assign(meeting.Id, "ch1:speaker_0", jo, SpeakerAssignmentSource.Channel);

        var assignment = context.SpeakerAssignments.Single();
        assignment.PersonId.ShouldBe(ada.Id);
        assignment.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
    }

    [Fact]
    public void A_person_resolving_a_label_overwrites_what_the_recording_settled()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("una reunion");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Assign(meeting.Id, "ch1:speaker_0", ada, SpeakerAssignmentSource.Channel);
        human.Assign(meeting.Id, "ch1:speaker_0", jo);

        var assignment = context.SpeakerAssignments.Single();
        assignment.PersonId.ShouldBe(jo.Id);
        assignment.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
    }

    [Fact]
    public void A_voice_no_turn_carries_is_forgotten_and_one_a_turn_carries_is_left_alone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("la daily");
        fixture.Spoke(meeting, ordinal: 0, AudioChannel.Microphone);
        var settled = human.Assign(meeting.Id, fixture.LabelOf(AudioChannel.Microphone), human.Add("Ada"));
        human.Assign(meeting.Id, fixture.LabelOf(AudioChannel.Loopback), human.Add("Jo"));

        human.RemoveUnusedAssignments(meeting.Id).ShouldBe(1);

        var kept = context.SpeakerAssignments.AsNoTracking().ShouldHaveSingleItem();
        kept.SpeakerLabel.ShouldBe(fixture.LabelOf(AudioChannel.Microphone));
        kept.PersonId.ShouldBe(settled.PersonId);
        kept.AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
        kept.AssignedAt.ShouldBe(settled.AssignedAt);
    }

    [Fact]
    public void Forgetting_a_voice_reaches_no_other_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var rendered = fixture.Meeting("la que se re-renderiza");
        var untouched = fixture.Meeting("la otra");
        var label = fixture.LabelOf(AudioChannel.Microphone);
        var ada = human.Add("Ada");

        fixture.Spoke(untouched, ordinal: 0, AudioChannel.Microphone);
        human.Assign(rendered.Id, label, ada);
        human.Assign(untouched.Id, label, ada);

        human.RemoveUnusedAssignments(rendered.Id).ShouldBe(1);

        context.SpeakerAssignments.AsNoTracking().ShouldHaveSingleItem().MeetingId.ShouldBe(untouched.Id);
    }

    [Fact]
    public void Naming_somebody_under_both_roles_keeps_the_other_when_one_comes_off()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("un 1:1");
        var jo = human.Add("Jo");

        human.Name(meeting.Id, jo, MeetingPersonRole.Attended);
        human.Name(meeting.Id, jo, MeetingPersonRole.Subject);
        human.Name(meeting.Id, jo, MeetingPersonRole.Subject);
        context.MeetingPeople.Count().ShouldBe(2);

        human.Unname(meeting.Id, jo, MeetingPersonRole.Attended);

        context.MeetingPeople.Single().Role.ShouldBe(MeetingPersonRole.Subject);
    }

    [Fact]
    public void Unlinking_one_node_leaves_the_others()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("dos proyectos");
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        var huemul = human.Under(techsed, NodeKind.Initiative, "Huemul");

        human.Link(meeting.Id, coati, MeetingNodeRole.WorkOf);
        human.Link(meeting.Id, huemul, MeetingNodeRole.WorkOf);
        human.Link(meeting.Id, huemul, MeetingNodeRole.WorkOf);
        context.MeetingNodes.Count().ShouldBe(2);

        human.Unlink(meeting.Id, coati, MeetingNodeRole.WorkOf);
        human.Unlink(meeting.Id, coati, MeetingNodeRole.About);

        context.MeetingNodes.Single().NodeId.ShouldBe(huemul.Id);
    }

    [Fact]
    public void Renaming_somebody_leaves_them_on_the_meetings_that_named_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var meeting = fixture.Meeting("una reunion");
        var person = human.Add("Ada L.");
        human.Name(meeting.Id, person, MeetingPersonRole.Attended);
        var before = person.UpdatedAt;

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        human.Rename(person, "Ada Lovelace");

        var stored = context.People.Single();
        stored.Id.ShouldBe(person.Id);
        stored.DisplayName.ShouldBe("Ada Lovelace");
        stored.CreatedAt.ShouldBe(before);
        stored.UpdatedAt.ShouldBeGreaterThan(before);
        context.MeetingPeople.Single().PersonId.ShouldBe(person.Id);
    }

    [Fact]
    public void Renaming_a_node_leaves_every_meeting_filed_under_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var fixture = new CorpusEditingFixture(context, corpus.Root);
        var human = fixture.Editor;

        var techsed = human.Root(NodeKind.Organization, "Techsedd");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coaty");
        var topic = human.Under(coati, NodeKind.Topic, "difusion");
        var first = fixture.Meeting("la daily");
        var second = fixture.Meeting("la otra");

        human.Link(first.Id, topic, MeetingNodeRole.WorkOf);
        human.Link(second.Id, topic, MeetingNodeRole.WorkOf);

        human.Rename(techsed, "TechSed").ShouldNotBeNull();
        human.Rename(coati, "Coati").ShouldNotBeNull();
        human.Rename(topic, "Difusión").ShouldNotBeNull();

        context.MeetingNodes.Count().ShouldBe(2);
        context.Nodes.Single(node => node.Id == techsed.Id).Name.ShouldBe("TechSed");
        context.Nodes.Single(node => node.Id == coati.Id).Name.ShouldBe("Coati");
        context.Nodes.Single(node => node.Id == topic.Id).Name.ShouldBe("Difusión");

        var classifying = new MeetingClassificationRepository(context, fixture.Clock);

        foreach (var meeting in new[] { first, second })
        {
            var read = classifying.Of(meeting.Id);
            read.Chosen.WorkOf.Single().Nodes.ShouldBe([techsed.Id, coati.Id, topic.Id]);
            read.Tree.Single(node => node.Id == topic.Id).Name.ShouldBe("Difusión");
        }
    }

    [Fact]
    public void Renaming_an_organization_leaves_every_affiliation_to_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        var techsed = human.Root(NodeKind.Organization, "Techsedd");
        var ada = human.Add("Ada");
        var jo = human.Add("Jo");

        human.Join(ada, techsed);
        human.Join(jo, techsed);

        human.Rename(techsed, "TechSed").ShouldNotBeNull();

        context.Affiliations.Count().ShouldBe(2);
        context.Affiliations.ToArray().ShouldAllBe(spell => spell.OrganizationId == techsed.Id);
        context.Nodes.Single().Name.ShouldBe("TechSed");
    }

    [Fact]
    public void Renaming_something_this_corpus_no_longer_holds_answers_with_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var ada = human.Add("Ada");

        context.Nodes.Remove(context.Nodes.Single(node => node.Id == techsed.Id));
        context.People.Remove(context.People.Single(person => person.Id == ada.Id));
        context.SaveChanges();

        human.Rename(techsed, "otro").ShouldBeNull();
        human.Rename(ada, "otra").ShouldBeNull();

        context.Nodes.ShouldBeEmpty();
        context.People.ShouldBeEmpty();
    }

    [Fact]
    public void A_name_something_beside_it_already_carries_is_refused_in_words()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditingFixture(context, corpus.Root).Editor;

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var mistyped = human.Root(NodeKind.Organization, "Techsedd");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");

        Should.Throw<ClassificationException>(() => human.Rename(mistyped, "TechSed"))
            .Message.ShouldContain("TechSed");

        Should.Throw<ClassificationException>(() => human.Root(NodeKind.Organization, "TechSed"));
        Should.Throw<ClassificationException>(() => human.Under(techsed, NodeKind.Initiative, "Coati"));

        human.Under(mistyped, NodeKind.Initiative, "Coati").ShouldNotBeNull();

        human.Rename(coati, "Coati").ShouldNotBeNull();

        context.Nodes.Count().ShouldBe(4);
        context.Nodes.Single(node => node.Id == mistyped.Id).Name.ShouldBe("Techsedd");
    }

}

internal sealed class CorpusEditingFixture
{
    public static readonly UtcTimestamp Interviewed = On(2025, 3, 4);

    public static readonly UtcTimestamp Hired = On(2025, 4, 1);

    public static readonly UtcTimestamp Now = On(2026, 8, 7);

    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly CorpusDbContext _context;

    public CorpusEditingFixture(CorpusDbContext context, DirectoryInfo root)
    {
        _context = context;
        Clock = new SteppedClock(Now.Value);
        Editor = new TestCorpusEditor(context, Clock);
    }

    public SteppedClock Clock { get; }

    public TestCorpusEditor Editor { get; }

    public Meeting Meeting(string title)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            Title = title,
            StartedAt = Now,
            SourceProfile = SourceProfile.Multichannel,
            Language = "es",
            CreatedAt = Now,
            UpdatedAt = Now,
        };

        _context.Meetings.Add(meeting);
        _context.SaveChanges();
        return meeting;
    }

    public string LabelOf(AudioChannel channel) => SpeakerLabels.For(channel, speaker: 0);

    public Utterance Spoke(Meeting meeting, int ordinal, AudioChannel channel)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        var turn = new Utterance
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            Ordinal = ordinal,
            Start = Duration.FromMilliseconds(ordinal * 1_000),
            End = Duration.FromMilliseconds((ordinal * 1_000) + 500),
            Channel = channel,
            SpeakerLabel = LabelOf(channel),
            Text = "algo dicho",
        };

        _context.Utterances.Add(turn);
        _context.SaveChanges();
        return turn;
    }

    public Guid ExtractionRunId(Meeting meeting)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        var job = Text(Guid.NewGuid());
        var run = Guid.NewGuid();
        var owner = Text(meeting.Id);

        Sql.Execute(_context, $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{job}', '{owner}', 'extract', 'succeeded', 'extract/{owner}', '{Now}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{Text(run)}', '{owner}', '{job}', 'claude_code', '1', '1', '{Sha256}', '{Now}', '{Now}');
            """);

        return run;
    }

    public Decision Decided(Meeting meeting, Guid runId, Person by)
    {
        ArgumentNullException.ThrowIfNull(meeting);
        ArgumentNullException.ThrowIfNull(by);

        _context.Utterances.Add(new Utterance
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            Ordinal = 0,
            Start = Duration.FromMilliseconds(1_000),
            End = Duration.FromMilliseconds(1_500),
            Channel = AudioChannel.Microphone,
            SpeakerLabel = "ch1:speaker_0",
            Text = "lo hacemos asi",
        });

        var decision = new Decision
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            ExtractionRunId = runId,
            Ordinal = 0,
            Statement = "se hace asi",
            DecidedByPersonId = by.Id,
            Evidence = new Citation
            {
                MeetingId = meeting.Id,
                UtteranceOrdinal = 0,
                Start = Duration.FromMilliseconds(1_000),
                End = Duration.FromMilliseconds(1_500),
                SpeakerLabel = "ch1:speaker_0",
                QuotedText = "lo hacemos asi",
                SourceArtifactSha256 = Sha256,
            },
            CreatedAt = Now,
        };

        _context.Decisions.Add(decision);
        _context.SaveChanges();
        return decision;
    }

    private static string Text(Guid id) => id.ToString().ToUpperInvariant();

    private static UtcTimestamp On(int year, int month, int day) =>
        UtcTimestamp.From(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));
}

internal sealed class SteppedClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}
