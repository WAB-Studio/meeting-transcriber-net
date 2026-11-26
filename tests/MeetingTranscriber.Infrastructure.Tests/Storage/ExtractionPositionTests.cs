using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class ExtractionPositionTests
{
    private const string MeetingId = "11111111-1111-1111-1111-111111111111";
    private const string ExtractionRunId = "22222222-2222-2222-2222-222222222222";
    private const string JobId = "44444444-4444-4444-4444-444444444444";
    private const string When = "2026-08-05T14:00:00.000Z";
    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    public static TheoryData<string, string> Positioned =>
        new() { { "decisions", "statement" }, { "action_items", "statement" }, { "open_questions", "question" } };

    private static readonly string[] Probed =
        ["action_item_progress", "action_items", "decisions", "open_questions"];

    [Fact]
    public void A_position_in_an_extraction_belongs_to_one_row_wherever_it_is_stored()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var anchored = Anchored(context);

        anchored.ShouldNotBeEmpty();
        foreach (var table in anchored)
        {
            var columns = Columns(context, table);

            columns.ShouldContain("extraction_run_id", $"'{table}' is named by its extraction");
            columns.ShouldContain("ordinal", $"'{table}' is named by its position in that extraction");

            var unique = Sql.Strings(context, $"""
                SELECT name FROM pragma_index_list('{table}') WHERE "unique" = 1;
                """);

            var anchor = unique.Any(index => Sql
                .Strings(context, $"SELECT name FROM pragma_index_info('{index}') ORDER BY name;")
                .SequenceEqual(["extraction_run_id", "ordinal"]));

            anchor.ShouldBeTrue(
                $"'{table}' is named by its extraction and its position, and nothing stops two rows "
                + "from sharing one — so what somebody pinned there could come to mean either");

            Sql.Strings(context, $"""
                SELECT "table" FROM pragma_foreign_key_list('{table}') WHERE "from" = 'extraction_run_id';
                """).ShouldContain(
                    "extraction_runs",
                    $"'{table}' names a run, so it cannot be left holding one the corpus does not have");
        }
    }

    [Fact]
    public void Nothing_the_model_anchors_goes_unprobed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Anchored(context).ShouldBe(
            Probed,
            "a row named by its extraction and its position is refused a second one at that position "
            + "by the database, and nothing here has watched this table do it");
    }

    [Theory]
    [MemberData(nameof(Positioned))]
    public void One_extraction_cannot_put_two_things_in_the_same_position(string table, string text)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Extracted(context);

        Insert(context, table, text, id: "first", ordinal: 0, line: "lo que salió de la reunión");

        Should.Throw<SqliteException>(() => Insert(
            context, table, text, id: "second", ordinal: 0, line: "lo mismo, dicho de otra forma"));
    }

    [Theory]
    [MemberData(nameof(Positioned))]
    public void The_same_position_in_another_extraction_is_another_position(string table, string text)
    {
        const string secondJob = "55555555-5555-5555-5555-555555555555";
        const string secondRun = "66666666-6666-6666-6666-666666666666";

        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Extracted(context);
        Extracted(context, job: secondJob, run: secondRun, key: "extract/2");

        Insert(context, table, text, id: "first", ordinal: 0, line: "lo de la primera corrida");

        Should.NotThrow(() => Insert(
            context, table, text, id: "second", ordinal: 0, line: "lo de la segunda", run: secondRun));
    }

    [Theory]
    [MemberData(nameof(Positioned))]
    public void A_position_that_is_not_a_position_is_refused(string table, string text)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Extracted(context);

        Should.Throw<SqliteException>(() => Insert(
            context, table, text, id: "before", ordinal: -1, line: "antes de la primera"));
    }

    [Fact]
    public void A_position_that_is_not_a_position_is_refused_of_a_note_as_well()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Extracted(context);

        Should.Throw<SqliteException>(() => Sql.Execute(context, $"""
            INSERT INTO action_item_progress (extraction_run_id, ordinal, state, owner_person_id, updated_at)
            VALUES ('{ExtractionRunId}', -1, 'open', NULL, '{When}');
            """));
    }

    [Fact]
    public void An_open_question_cannot_cite_a_turn_the_meeting_never_had()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Extracted(context);

        Should.Throw<SqliteException>(() => Insert(
            context,
            "open_questions",
            "question",
            id: "invented",
            ordinal: 0,
            line: "¿esto lo dijo alguien?",
            utteranceOrdinal: 7));
    }

    private static string[] Anchored(CorpusDbContext context) =>
        context.Model.GetEntityTypes()
            .Where(entity => typeof(IExtractionPosition).IsAssignableFrom(entity.ClrType))
            .Select(entity => entity.GetTableName()!)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static List<string> Columns(CorpusDbContext context, string table) =>
        Sql.Strings(context, $"SELECT name FROM pragma_table_info('{table}');");

    private static void Insert(
        CorpusDbContext context,
        string table,
        string text,
        string id,
        int ordinal,
        string line,
        string run = ExtractionRunId,
        int utteranceOrdinal = 0) =>
        Sql.Execute(context, $"""
            INSERT INTO {table} (
                id, meeting_id, extraction_run_id, ordinal, {text}, created_at,
                utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text, source_artifact_sha256)
            VALUES (
                '{id}', '{MeetingId}', '{run}', {ordinal}, '{line}', '{When}',
                {utteranceOrdinal}, 0, 1000, 'ch0:speaker_0', '{line}', '{Sha256}');
            """);

    private static void Extracted(
        CorpusDbContext context,
        string job = JobId,
        string run = ExtractionRunId,
        string key = "extract/1")
    {
        if (Sql.Scalar(context, $"SELECT count(*) FROM meetings WHERE id = '{MeetingId}';") is 0L)
        {
            Sql.Execute(context, $"""
                INSERT INTO meetings (id, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
                VALUES ('{MeetingId}', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}');
                INSERT INTO utterances (id, meeting_id, ordinal, start_ms, end_ms, channel, speaker_label, text)
                VALUES ('u0', '{MeetingId}', 0, 0, 1000, 0, 'ch0:speaker_0', 'lo que se dijo');
                """);
        }

        Sql.Execute(context, $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{job}', '{MeetingId}', 'extract', 'succeeded', '{key}', '{When}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{run}', '{MeetingId}', '{job}', 'claude_code', '1', '1', '{Sha256}', '{When}', '{When}');
            """);
    }
}
