using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed record CorpusProblem(string Check, string? Table, string Detail)
{
    public override string ToString() =>
        Table is null ? $"{Check}: {Detail}" : $"{Check}: {Table}: {Detail}";
}

public static class CorpusIntegrity
{
    public static IReadOnlyList<string> SearchIndexes { get; } =
    [
        "utterances_fts",
        "summaries_fts",
        "meetings_fts",
        "labels_fts",
        "meeting_types_fts",
        "people_fts",
        "decisions_fts",
        "action_items_fts",
        "open_questions_fts",
    ];

    public static IReadOnlyList<CorpusProblem> Check(CorpusDbContext context)
    {
        var problems = new List<CorpusProblem>();
        problems.AddRange(FileIsIntact(context));
        problems.AddRange(EveryReferencePointsAtSomething(context));
        problems.AddRange(SearchMatchesWhatItIndexes(context));
        return problems;
    }

    public static void Compact(CorpusDbContext context)
    {
        Execute(context, "VACUUM;");
        RebuildSearchIndexes(context);
    }

    // FTS5's own 'rebuild' command, which re-reads each index from the table it mirrors.
    public static void RebuildSearchIndexes(CorpusDbContext context)
    {
        foreach (var index in SearchIndexes)
        {
            Execute(context, $"INSERT INTO {index} ({index}) VALUES ('rebuild');");
        }
    }

    private static IEnumerable<CorpusProblem> FileIsIntact(CorpusDbContext context) => RawSql.Rows(
            context,
            "PRAGMA integrity_check;",
            reader => reader.GetString(0))
        .Where(line => !string.Equals(line, "ok", StringComparison.Ordinal))
        .Select(line => new CorpusProblem("integrity_check", null, line));

    private static IEnumerable<CorpusProblem> EveryReferencePointsAtSomething(CorpusDbContext context) => RawSql.Rows(
        context,
        "PRAGMA foreign_key_check;",
        reader => new CorpusProblem(
            "foreign_key_check",
            reader.GetString(0),
            reader.IsDBNull(1)
                ? $"a row points at nothing in '{reader.GetString(2)}'"
                : $"row {reader.GetInt64(1)} points at nothing in '{reader.GetString(2)}'"));

    // FTS5's 'integrity-check' command throws when an index disagrees with its table; it is written
    // as an INSERT, so it needs a writable connection.
    private static List<CorpusProblem> SearchMatchesWhatItIndexes(CorpusDbContext context)
    {
        var problems = new List<CorpusProblem>();
        foreach (var index in SearchIndexes)
        {
            try
            {
                Execute(context, $"INSERT INTO {index} ({index}, rank) VALUES ('integrity-check', 1);");
            }
            catch (SqliteException corrupt)
            {
                problems.Add(new CorpusProblem(
                    "fts_integrity_check",
                    index,
                    $"the index does not match the table it indexes ({corrupt.Message.TrimEnd('.')}); "
                    + "rebuilding it is safe and is what fixes this"));
            }
        }

        return problems;
    }

    private static void Execute(CorpusDbContext context, string sql) =>
        context.Database.ExecuteSqlRaw(sql);
}
