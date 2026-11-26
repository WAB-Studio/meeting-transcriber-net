using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public class CorpusStatementsTests
{
    private static readonly UtcTimestamp August =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));

    private static readonly UtcTimestamp July =
        UtcTimestamp.From(new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Only_the_extraction_a_person_accepted_last_answers()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, August);

        MeetingRows.Extracted(context, meeting, August, accepted: August, "the first go");
        MeetingRows.Extracted(
            context,
            meeting,
            August,
            accepted: UtcTimestamp.From(August.Value.AddHours(1)),
            "the second go");

        var settled = CorpusStatements.Of(context, InsightKind.Decision, null, null, 20);

        settled.Count.ShouldBe(1);
        settled[0].Says.ShouldBe("the second go");
        settled[0].MeetingId.ShouldBe(meeting);
        settled[0].StartedAt.ShouldBe(August);
        settled[0].TurnOrdinal.ShouldBe(0);
        settled[0].At.ShouldBe(MeetingRows.At(0));
        settled[0].SpeakerLabel.ShouldBe(MeetingRows.SpeakerLabel);
        settled[0].Quoted.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void A_statement_says_what_its_quotation_was_read_out_of()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, August);

        MeetingRows.Extracted(context, meeting, August, accepted: August, "what was settled");

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20)
            .Single()
            .SourceSha256
            .ShouldBe(MeetingRows.QuotedFromSha256);
    }

    [Fact]
    public void A_statement_names_whoever_said_it_once_somebody_named_the_voice()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var node = human.Root(NodeKind.Organization, "acme");
        var meeting = Extracted(context, August, "lo que se dijo");
        human.Link(meeting, node, MeetingNodeRole.WorkOf);

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20).Single().SpeakerName.ShouldBeNull();
        CorpusStatements.Under(context, node.Id, 20)
            .Single(statement => statement.Kind == InsightKind.Decision)
            .SpeakerName.ShouldBeNull();

        var somebody = human.Add("Renata");
        human.Assign(meeting, MeetingRows.SpeakerLabel, somebody);

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20)
            .Single()
            .SpeakerName
            .ShouldBe("Renata");
        CorpusStatements.Under(context, node.Id, 20)
            .Single(statement => statement.Kind == InsightKind.Decision)
            .SpeakerName
            .ShouldBe("Renata");
    }

    [Fact]
    public void An_extraction_nobody_accepted_says_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, August);

        MeetingRows.Extracted(context, meeting, August, accepted: null, "never accepted");

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20).ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_on_its_way_out_says_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, August);

        MeetingRows.Extracted(context, meeting, August, accepted: August, "what was settled");

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20).Count.ShouldBe(1);

        var onItsWayOut = context.Meetings.Single(row => row.Id == meeting);
        onItsWayOut.LifecycleState = LifecycleState.Deleting;

        onItsWayOut.DeletedAt = August;
        context.SaveChanges();

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20).ShouldBeEmpty();
    }

    [Fact]
    public void The_window_is_the_meetings_own_start_and_takes_neither_end_twice()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Extracted(context, July, "july");
        Extracted(context, August, "august");

        var wholeOfAugust = CorpusStatements.Of(
            context,
            InsightKind.Decision,
            UtcTimestamp.From(new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero)),
            UtcTimestamp.From(new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero)),
            20);

        wholeOfAugust.Select(statement => statement.Says).ShouldBe(["august"]);

        CorpusStatements.Of(context, InsightKind.Decision, null, August, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["july"]);

        CorpusStatements.Of(context, InsightKind.Decision, August, null, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["august"]);
    }

    [Fact]
    public void The_newest_meeting_answers_first_and_the_limit_is_kept()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Extracted(context, July, "july");
        Extracted(context, August, "august");

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["august", "july"]);

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 1)
            .Select(statement => statement.Says)
            .ShouldBe(["august"]);
    }

    [Fact]
    public void Every_section_answers_about_itself()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Extracted(context, August, "what was settled");

        CorpusStatements.Of(context, InsightKind.Decision, null, null, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["what was settled"]);

        CorpusStatements.Of(context, InsightKind.Action, null, null, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["what was settled, to do"]);

        CorpusStatements.Of(context, InsightKind.Question, null, null, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["what was settled, unresolved"]);
    }

    [Fact]
    public void Both_reads_of_a_statement_answer_with_the_same_ten_fields()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var node = human.Root(NodeKind.Organization, "acme");
        var meeting = Extracted(context, August, "lo que se dijo");
        human.Link(meeting, node, MeetingNodeRole.WorkOf);

        var of = CorpusStatements.Of(context, InsightKind.Decision, null, null, 20).Single();
        var under = CorpusStatements.Under(context, node.Id, 20)
            .Single(statement => statement.Kind == InsightKind.Decision);

        of.MeetingId.ShouldBe(under.MeetingId);
        of.StartedAt.ShouldBe(under.StartedAt);
        of.Title.ShouldBe(under.Title);
        of.Says.ShouldBe(under.Says);
        of.TurnOrdinal.ShouldBe(under.TurnOrdinal);
        of.At.ShouldBe(under.At);
        of.Quoted.ShouldBe(under.Quoted);
        of.SpeakerLabel.ShouldBe(under.SpeakerLabel);
        of.SourceSha256.ShouldBe(under.SourceSha256);
        of.SpeakerName.ShouldBe(under.SpeakerName);
    }

    [Fact]
    public void A_nodes_own_meetings_come_back_oldest_first()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var root = human.Root(NodeKind.Organization, "acme");

        var julyMeeting = Extracted(context, July, "july");
        var augustMeeting = Extracted(context, August, "august");
        human.Link(julyMeeting, root, MeetingNodeRole.WorkOf);
        human.Link(augustMeeting, root, MeetingNodeRole.WorkOf);

        CorpusStatements.Under(context, root.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe([
                "july", "july, to do", "july, unresolved",
                "august", "august, to do", "august, unresolved",
            ]);
    }

    [Fact]
    public void A_node_answers_with_everything_hanging_off_its_children()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var organization = human.Root(NodeKind.Organization, "acme");
        var initiative = human.Under(organization, NodeKind.Initiative, "migración");
        var topic = human.Under(initiative, NodeKind.Topic, "corte de agosto");

        var onOrganization = Extracted(context, August, "sobre la organización");
        human.Link(onOrganization, organization, MeetingNodeRole.WorkOf);

        var onInitiative = Extracted(context, UtcTimestamp.From(August.Value.AddHours(1)), "sobre la iniciativa");
        human.Link(onInitiative, initiative, MeetingNodeRole.WorkOf);

        var onTopic = Extracted(context, UtcTimestamp.From(August.Value.AddHours(2)), "sobre el tema");
        human.Link(onTopic, topic, MeetingNodeRole.WorkOf);

        CorpusStatements.Under(context, organization.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe([
                "sobre la organización", "sobre la organización, to do", "sobre la organización, unresolved",
                "sobre la iniciativa", "sobre la iniciativa, to do", "sobre la iniciativa, unresolved",
                "sobre el tema", "sobre el tema, to do", "sobre el tema, unresolved",
            ]);

        CorpusStatements.Under(context, initiative.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe([
                "sobre la iniciativa", "sobre la iniciativa, to do", "sobre la iniciativa, unresolved",
                "sobre el tema", "sobre el tema, to do", "sobre el tema, unresolved",
            ]);

        CorpusStatements.Under(context, topic.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["sobre el tema", "sobre el tema, to do", "sobre el tema, unresolved"]);
    }

    [Fact]
    public void A_meeting_filed_under_two_nodes_below_one_parent_is_answered_once()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var initiative = human.Root(NodeKind.Initiative, "migración");
        var first = human.Under(initiative, NodeKind.Topic, "primer tema");
        var second = human.Under(initiative, NodeKind.Topic, "segundo tema");

        var meeting = Extracted(context, August, "lo que se dijo");
        human.Link(meeting, first, MeetingNodeRole.WorkOf);
        human.Link(meeting, second, MeetingNodeRole.WorkOf);

        CorpusStatements.Under(context, initiative.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["lo que se dijo", "lo que se dijo, to do", "lo que se dijo, unresolved"]);
    }

    [Fact]
    public void The_three_sections_come_back_interleaved_in_the_order_they_were_said()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var node = human.Root(NodeKind.Organization, "lo que importa");

        var meeting = MeetingRows.Recorded(context, August, ["uno", "dos", "tres", "cuatro"]);
        var run = MeetingRows.Extracted(context, meeting, August, accepted: August, "lo primero");
        human.Link(meeting, node, MeetingNodeRole.WorkOf);

        MeetingRows.Add(context, new ActionItem
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run,
            Ordinal = 1,
            Statement = "algo",
            Evidence = MeetingRows.Citing(context, meeting, 0),
            CreatedAt = August,
        });

        MeetingRows.Add(context, new Decision
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run,
            Ordinal = 1,
            Statement = "lo segundo",
            Evidence = MeetingRows.Citing(context, meeting, 2),
            CreatedAt = August,
        });

        CorpusStatements.Under(context, node.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["lo primero", "algo", "lo primero, to do", "lo primero, unresolved", "lo segundo"]);
    }

    [Fact]
    public void Only_the_extraction_a_person_accepted_last_answers_about_a_node()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var node = human.Root(NodeKind.Organization, "lo que importa");
        var meeting = Recorded(context, August);
        human.Link(meeting, node, MeetingNodeRole.WorkOf);

        MeetingRows.Extracted(context, meeting, August, accepted: August, "the first go");
        MeetingRows.Extracted(
            context,
            meeting,
            August,
            accepted: UtcTimestamp.From(August.Value.AddHours(1)),
            "the second go");

        CorpusStatements.Under(context, node.Id, 20)
            .Select(statement => statement.Says)
            .ShouldBe(["the second go", "the second go, to do", "the second go, unresolved"]);
    }

    [Fact]
    public void A_meeting_on_its_way_out_says_nothing_about_its_node()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new TestCorpusEditor(context, August);
        var node = human.Root(NodeKind.Organization, "lo que importa");
        var meeting = Recorded(context, August);
        human.Link(meeting, node, MeetingNodeRole.WorkOf);

        MeetingRows.Extracted(context, meeting, August, accepted: August, "what was settled");

        CorpusStatements.Under(context, node.Id, 20).Count.ShouldBe(3);

        var onItsWayOut = context.Meetings.Single(row => row.Id == meeting);
        onItsWayOut.LifecycleState = LifecycleState.Deleting;
        onItsWayOut.DeletedAt = August;
        context.SaveChanges();

        CorpusStatements.Under(context, node.Id, 20).ShouldBeEmpty();
    }

    [Fact]
    public void A_node_this_corpus_does_not_hold_is_refused_by_name()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var missing = Guid.NewGuid();

        Should.Throw<ClassificationException>(() => CorpusStatements.Under(context, missing, 20))
            .Message.ShouldContain(missing.ToString());
    }

    private static Guid Recorded(CorpusDbContext context, UtcTimestamp when) =>
        MeetingRows.Recorded(context, when, ["lo que se dijo"]);

    private static Guid Extracted(CorpusDbContext context, UtcTimestamp when, string saying)
    {
        var meeting = Recorded(context, when);
        MeetingRows.Extracted(context, meeting, when, accepted: when, saying);
        return meeting;
    }
}
