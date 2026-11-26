using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed record CorpusProblem(string Check, string? Table, string Detail)
{
    public override string ToString() =>
        Table is null ? $"{Check}: {Detail}" : $"{Check}: {Table}: {Detail}";
}

public sealed class CorpusIntegrityException(IReadOnlyList<CorpusProblem> problems)
    : Exception($"The corpus is not sound:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}")
{
    public IReadOnlyList<CorpusProblem> Problems { get; } = problems;
}

public static class CorpusIntegrity
{
    public static IReadOnlyList<string> SearchIndexes { get; } =
    [
        "utterances_fts",
        "summaries_fts",
        "meetings_fts",
        "nodes_fts",
        "people_fts",
        "decisions_fts",
        "action_items_fts",
        "open_questions_fts",
    ];

    public static IReadOnlyList<CorpusProblem> Check(CorpusDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var problems = new List<CorpusProblem>();
        problems.AddRange(FileIsIntact(context));
        problems.AddRange(EveryReferencePointsAtSomething(context));
        problems.AddRange(SearchMatchesWhatItIndexes(context));
        return problems;
    }

    public static void Ensure(CorpusDbContext context)
    {
        var problems = Check(context);
        if (problems.Count > 0)
        {
            throw new CorpusIntegrityException(problems);
        }
    }

    public static void Compact(CorpusDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Execute(context, "VACUUM;");
        RebuildSearchIndexes(context);
    }

    public static void RebuildSearchIndexes(CorpusDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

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

    private static IEnumerable<CorpusProblem> SearchMatchesWhatItIndexes(CorpusDbContext context)
    {
        foreach (var index in SearchIndexes)
        {
            SqliteException? failure = null;
            try
            {
                Execute(context, $"INSERT INTO {index} ({index}, rank) VALUES ('integrity-check', 1);");
            }
            catch (SqliteException corrupt)
            {
                failure = corrupt;
            }

            if (failure is not null)
            {
                yield return new CorpusProblem(
                    "fts_integrity_check",
                    index,
                    $"the index does not match the table it indexes ({failure.Message.TrimEnd('.')}); "
                    + "rebuilding it is safe and is what fixes this");
            }
        }
    }

    private static void Execute(CorpusDbContext context, string sql) =>
        context.Database.ExecuteSqlRaw(sql);
}
