using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.Data.Sqlite;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusRebuildTests
{
    private const string MeetingId = "11111111-1111-1111-1111-111111111111";
    private const string ExtractionRunId = "22222222-2222-2222-2222-222222222222";
    private const string PersonId = "33333333-3333-3333-3333-333333333333";
    private const string JobId = "44444444-4444-4444-4444-444444444444";
    private const string When = "2026-08-05T14:00:00.000Z";
    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    private static readonly string[] Derived =
        ["action_items", "decisions", "open_questions", "summaries", "utterances"];

    private static readonly string[] HumanLayerTables =
    [
        "nodes",
        "meeting_nodes",
        "templates",
        "template_nodes",
        "template_people",
        "people",
        "affiliations",
        "meeting_people",
        "speaker_assignments",
        "terminology_corrections",
        "action_item_progress",
    ];

    [Fact]
    public void Rebuilding_the_projections_leaves_every_action_where_its_owner_left_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");

        Sql.Execute(context, $"""
            INSERT INTO action_item_progress (extraction_run_id, ordinal, state, owner_person_id, updated_at)
            VALUES ('{ExtractionRunId}', 0, 'done', '{PersonId}', '{When}'),
                   ('{ExtractionRunId}', 1, 'dropped', NULL, '{When}');
            """);

        Rebuild(context);

        Sql.Scalar(context, "SELECT count(*) FROM action_items WHERE id LIKE 'second-%';").ShouldBe(2L);
        Sql.Scalar(context, $"""
            SELECT state FROM action_item_progress AS progress
            JOIN action_items AS action
              ON action.extraction_run_id = progress.extraction_run_id AND action.ordinal = progress.ordinal
            WHERE action.statement = 'send the budget';
            """).ShouldBe("done");
        Sql.Scalar(context, $"""
            SELECT owner_person_id FROM action_item_progress AS progress
            JOIN action_items AS action
              ON action.extraction_run_id = progress.extraction_run_id AND action.ordinal = progress.ordinal
            WHERE action.statement = 'send the budget';
            """).ShouldBe(PersonId);
        Sql.Scalar(context, $"SELECT state FROM action_item_progress WHERE ordinal = 1;").ShouldBe("dropped");
        Sql.Scalar(context, "SELECT count(*) FROM action_item_progress;").ShouldBe(2L);
    }

    [Fact]
    public void What_a_person_moved_is_not_a_column_of_what_the_rebuild_deletes()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var derived = Sql.Strings(context, "SELECT name FROM pragma_table_info('action_items');");
        derived.ShouldNotContain("state");
        derived.ShouldNotContain("owner_person_id");
        derived.ShouldContain("ordinal");

        var human = Sql.Strings(context, "SELECT name FROM pragma_table_info('action_item_progress');");
        human.ShouldBe(["extraction_run_id", "ordinal", "state", "owner_person_id", "updated_at"], ignoreOrder: true);
    }

    [Fact]
    public void Rebuilding_the_turns_leaves_every_claim_on_the_turn_it_came_from()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");

        Rebuild(context);

        Sql.Scalar(context, "SELECT count(*) FROM utterances WHERE id LIKE 'first-%';").ShouldBe(0L);
        Sql.Scalar(context, """
            SELECT turn.text FROM action_items AS action
            JOIN utterances AS turn
              ON turn.meeting_id = action.meeting_id AND turn.ordinal = action.utterance_ordinal
            WHERE action.statement = 'book the room';
            """).ShouldBe("turn 1");
        Sql.Scalar(context, """
            SELECT turn.text FROM decisions AS decision
            JOIN utterances AS turn
              ON turn.meeting_id = decision.meeting_id AND turn.ordinal = decision.utterance_ordinal
            WHERE decision.statement = 'the budget goes up';
            """).ShouldBe("turn 0");
    }

    [Fact]
    public void Rebuilding_puts_everything_an_extraction_produced_back_at_its_own_position()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");

        var before = Positions(context);
        before.Count.ShouldBe(4);

        Rebuild(context);

        Sql.Scalar(context, """
            SELECT count(*) FROM (
                SELECT id FROM decisions UNION ALL SELECT id FROM action_items
                UNION ALL SELECT id FROM open_questions)
            WHERE id LIKE 'first-%';
            """).ShouldBe(0L);
        Positions(context).ShouldBe(before);
    }

    [Fact]
    public void A_claim_cannot_cite_a_turn_the_meeting_never_had()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");

        Should.Throw<SqliteException>(() => InsertAction(
            context,
            generation: "invented",
            ordinal: 2,
            statement: "read the minutes",
            utteranceOrdinal: 7));
    }

    [Fact]
    public void Deleting_turns_a_claim_cites_fails_instead_of_taking_the_claim_along()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");

        Should.Throw<SqliteException>(() => Sql.Execute(context, "DELETE FROM utterances;"));

        Sql.Scalar(context, "SELECT count(*) FROM action_items;").ShouldBe(2L);
        Sql.Scalar(context, "SELECT count(*) FROM utterances;").ShouldBe(2L);
    }

    [Fact]
    public void Deleting_a_meeting_still_takes_its_turns_its_actions_and_their_state()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");
        Sql.Execute(context, $"""
            INSERT INTO action_item_progress (extraction_run_id, ordinal, state, owner_person_id, updated_at)
            VALUES ('{ExtractionRunId}', 0, 'done', '{PersonId}', '{When}');
            """);

        Sql.Execute(context, $"DELETE FROM meetings WHERE id = '{MeetingId}';");

        Sql.Scalar(context, "SELECT count(*) FROM utterances;").ShouldBe(0L);
        Sql.Scalar(context, "SELECT count(*) FROM action_items;").ShouldBe(0L);
        Sql.Scalar(context, "SELECT count(*) FROM decisions;").ShouldBe(0L);
        Sql.Scalar(context, "SELECT count(*) FROM open_questions;").ShouldBe(0L);
        Sql.Scalar(context, "SELECT count(*) FROM action_item_progress;").ShouldBe(0L);
        Sql.Scalar(context, "SELECT count(*) FROM people;").ShouldBe(1L);
    }

    [Fact]
    public void A_second_extraction_leaves_the_first_ones_state_alone_and_starts_its_own_blank()
    {
        const string secondJob = "55555555-5555-5555-5555-555555555555";
        const string secondRun = "66666666-6666-6666-6666-666666666666";

        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");
        Sql.Execute(context, $"""
            INSERT INTO action_item_progress (extraction_run_id, ordinal, state, owner_person_id, updated_at)
            VALUES ('{ExtractionRunId}', 0, 'done', '{PersonId}', '{When}');
            """);

        Sql.Execute(context, $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{secondJob}', '{MeetingId}', 'extract', 'succeeded', 'extract/{MeetingId}/2', '{When}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{secondRun}', '{MeetingId}', '{secondJob}', 'claude_code', '2', '1', '{Sha256}', '{When}', '{When}');
            """);
        InsertAction(context, "second", ordinal: 0, statement: "chase the invoice", utteranceOrdinal: 0, extractionRunId: secondRun);
        InsertAction(context, "second", ordinal: 1, statement: "send the budget", utteranceOrdinal: 0, extractionRunId: secondRun);

        Sql.Scalar(context, $"SELECT count(*) FROM action_item_progress WHERE extraction_run_id = '{secondRun}';")
            .ShouldBe(0L);

        Sql.Scalar(context, $"SELECT state FROM action_item_progress WHERE extraction_run_id = '{ExtractionRunId}' AND ordinal = 0;")
            .ShouldBe("done");
        Sql.Scalar(context, $"SELECT count(*) FROM action_items WHERE extraction_run_id = '{ExtractionRunId}';")
            .ShouldBe(2L);
    }

    [Fact]
    public void Deleting_every_derived_row_and_projecting_again_leaves_every_other_table_as_it_was()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Project(context, generation: "first");
        WriteHumanLayer(context, corpus.Root);

        var before = Snapshot(context);

        foreach (var table in HumanLayerTables)
        {
            before.ShouldContain(row => row.StartsWith($"{table}: ", StringComparison.Ordinal), customMessage: table);
        }

        Rebuild(context);

        Snapshot(context).ShouldBe(before);
    }

    private static List<string> Positions(CorpusDbContext context) => Sql.Strings(context, """
        SELECT 'decision|' || extraction_run_id || '|' || ordinal || '|' || statement FROM decisions
        UNION ALL
        SELECT 'action|' || extraction_run_id || '|' || ordinal || '|' || statement FROM action_items
        UNION ALL
        SELECT 'question|' || extraction_run_id || '|' || ordinal || '|' || question FROM open_questions
        ORDER BY 1;
        """);

    private static List<string> Snapshot(CorpusDbContext context) =>
    [
        .. Sql.Tables(context)
            .Where(table => !Derived.Contains(table, StringComparer.Ordinal))
            .SelectMany(table => Sql.Rows(context, table).Select(row => $"{table}: {row}")),
    ];

    private static void WriteHumanLayer(CorpusDbContext context, DirectoryInfo root)
    {
        var clock = new SteppedClock(new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero));
        var human = new TestCorpusEditor(context, clock);
        var meeting = Guid.Parse(MeetingId);

        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        var ada = human.SetMe("Ada");
        var jo = human.Add("Jo");
        human.Keep(
            "trabajo",
            new MeetingFiling(
                null,
                [new ChosenPath([techsed.Id, coati.Id])],
                [],
                [],
                [new ChosenPerson(jo.Id, Attended: true, Subject: false)]));

        human.Join(ada, techsed);
        human.Link(meeting, coati, MeetingNodeRole.WorkOf);
        human.Link(meeting, techsed, MeetingNodeRole.Counterpart);
        human.Name(meeting, jo, MeetingPersonRole.Attended);
        human.Name(meeting, jo, MeetingPersonRole.Subject);
        human.Assign(meeting, "ch1:speaker_0", ada);
        human.Correct("quati", "Coati", under: coati);

        // Nothing in src marks an action any more, but corpora written before that still hold the rows.
        Sql.Execute(context, $"""
            INSERT INTO action_item_progress (extraction_run_id, ordinal, state, owner_person_id, updated_at)
            VALUES ('{ExtractionRunId}', 0, 'done', '{ada.Id.ToString().ToUpperInvariant()}', '{When}');
            """);

        Sql.Execute(context, $"UPDATE extraction_runs SET accepted_at = '{When}' WHERE id = '{ExtractionRunId}';");
        human.ShowSummary(meeting, Guid.Parse(ExtractionRunId));

        var stored = context.Meetings.Find(meeting)!;
        human.Rename(stored, "la daily del equipo");
    }

    private static void Rebuild(CorpusDbContext context)
    {
        Sql.Execute(context, "DELETE FROM action_items;");
        Sql.Execute(context, "DELETE FROM decisions;");
        Sql.Execute(context, "DELETE FROM open_questions;");
        Sql.Execute(context, "DELETE FROM summaries;");
        Sql.Execute(context, "DELETE FROM utterances;");

        Project(context, generation: "second", sources: false);
    }

    private static void Project(CorpusDbContext context, string generation, bool sources = true)
    {
        if (sources)
        {
            Sql.Execute(context, $"""
                INSERT INTO meetings (id, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
                VALUES ('{MeetingId}', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}');
                """);

            Sql.Execute(context, $"""
                INSERT INTO people (id, display_name, is_me, created_at, updated_at)
                VALUES ('{PersonId}', 'Ada', 0, '{When}', '{When}');
                """);

            Sql.Execute(context, $"""
                INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
                VALUES ('{JobId}', '{MeetingId}', 'extract', 'succeeded', 'extract/{MeetingId}', '{When}', 1);
                """);

            Sql.Execute(context, $"""
                INSERT INTO extraction_runs (id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, created_at)
                VALUES ('{ExtractionRunId}', '{MeetingId}', '{JobId}', 'claude_code', '1', '1', '{Sha256}', '{When}');
                """);
        }

        for (var ordinal = 0; ordinal < 2; ordinal++)
        {
            Sql.Execute(context, $"""
                INSERT INTO utterances (id, meeting_id, ordinal, start_ms, end_ms, channel, speaker_label, text)
                VALUES ('{generation}-u{ordinal}', '{MeetingId}', {ordinal}, {ordinal * 1000}, {(ordinal + 1) * 1000}, 0, 'channel_0', 'turn {ordinal}');
                """);
        }

        InsertDecision(context, generation, ordinal: 0, statement: "the budget goes up", utteranceOrdinal: 0);
        InsertAction(context, generation, ordinal: 0, statement: "send the budget", utteranceOrdinal: 0);
        InsertAction(context, generation, ordinal: 1, statement: "book the room", utteranceOrdinal: 1);
        InsertQuestion(context, generation, ordinal: 0, question: "who signs it off", utteranceOrdinal: 1);
    }

    private static void InsertAction(
        CorpusDbContext context,
        string generation,
        int ordinal,
        string statement,
        int utteranceOrdinal,
        string extractionRunId = ExtractionRunId) =>
        Sql.Execute(context, $"""
            INSERT INTO action_items (
                id, meeting_id, extraction_run_id, ordinal, statement, due_date, created_at,
                utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text, source_artifact_sha256)
            VALUES (
                '{generation}-a{ordinal}', '{MeetingId}', '{extractionRunId}', {ordinal}, '{statement}', NULL, '{When}',
                {utteranceOrdinal}, 0, 1000, 'channel_0', '{statement}', '{Sha256}');
            """);

    private static void InsertDecision(
        CorpusDbContext context,
        string generation,
        int ordinal,
        string statement,
        int utteranceOrdinal) =>
        Sql.Execute(context, $"""
            INSERT INTO decisions (
                id, meeting_id, extraction_run_id, ordinal, statement, decided_by_person_id, created_at,
                utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text, source_artifact_sha256)
            VALUES (
                '{generation}-d{ordinal}', '{MeetingId}', '{ExtractionRunId}', {ordinal}, '{statement}', NULL, '{When}',
                {utteranceOrdinal}, 0, 1000, 'channel_0', '{statement}', '{Sha256}');
            """);

    private static void InsertQuestion(
        CorpusDbContext context,
        string generation,
        int ordinal,
        string question,
        int utteranceOrdinal) =>
        Sql.Execute(context, $"""
            INSERT INTO open_questions (
                id, meeting_id, extraction_run_id, ordinal, question, created_at,
                utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text, source_artifact_sha256)
            VALUES (
                '{generation}-q{ordinal}', '{MeetingId}', '{ExtractionRunId}', {ordinal}, '{question}', '{When}',
                {utteranceOrdinal}, 0, 1000, 'channel_0', '{question}', '{Sha256}');
            """);
}
