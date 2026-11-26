using System.Data.Common;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public enum SearchSource
{
    Turn = 1,

    Summary = 2,

    Meeting = 3,

    Node = 4,

    Person = 5,

    Decision = 6,

    Action = 7,

    Question = 8,

    Voice = 9,
}

public sealed record SearchHit(
    Guid MeetingId,
    UtcTimestamp StartedAt,
    string? Title,
    SearchSource Source,
    string Snippet,
    int? Ordinal,
    Duration? Start,
    Duration? End);

public sealed class CorpusSearchException(string query, Exception cause)
    : Exception($"'{query}' is not a search this corpus can run: {cause.Message}", cause)
{
    public string Query { get; } = query;
}

public static class CorpusSearch
{
    public const int DefaultLimit = 20;

    private const int SnippetTokens = 12;

    private static readonly string Active = WireNames<LifecycleState>.Of(LifecycleState.Active);

    private static readonly string TurnSource = WireNames<SearchSource>.Of(SearchSource.Turn);

    private static readonly string SummarySource = WireNames<SearchSource>.Of(SearchSource.Summary);

    private static readonly string MeetingSource = WireNames<SearchSource>.Of(SearchSource.Meeting);

    private static readonly string NodeSource = WireNames<SearchSource>.Of(SearchSource.Node);

    private static readonly string PersonSource = WireNames<SearchSource>.Of(SearchSource.Person);

    private static readonly string DecisionSource = WireNames<SearchSource>.Of(SearchSource.Decision);

    private static readonly string ActionSource = WireNames<SearchSource>.Of(SearchSource.Action);

    private static readonly string QuestionSource = WireNames<SearchSource>.Of(SearchSource.Question);

    private static readonly string VoiceSource = WireNames<SearchSource>.Of(SearchSource.Voice);

    public static IReadOnlyList<SearchHit> Find(CorpusDbContext context, string query, int limit = DefaultLimit)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        try
        {
            var running = Widened(context, query);

            return RawSql.Rows(context, Sql, ReadHit, command =>
            {
                RawSql.Bind(command, "@query", running);
                RawSql.Bind(command, "@limit", limit);
                RawSql.Bind(command, "@active", Active);
            });
        }
        catch (SqliteException refused) when (IsAParseRefusal(refused))
        {
            throw new CorpusSearchException(query, refused);
        }
    }

    private static string Widened(CorpusDbContext context, string query)
    {
        var wrongs = WrongSpellingsOf(context, query);

        return wrongs.Count == 0
            ? query
            : $"({query}) OR {string.Join(" OR ", wrongs.Select(AsAPhrase))}";
    }

    internal static IReadOnlyList<string> WrongSpellingsOf(CorpusDbContext context, string term)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(term);

        term = term.Trim();
        if (term.Length >= 2 && term[0] is '"' && term[^1] is '"' && !term[1..^1].Contains('"', StringComparison.Ordinal))
        {
            term = term[1..^1].Trim();
        }

        if (term.Length == 0)
        {
            return [];
        }

        return context.TerminologyCorrections
            .AsNoTracking()
            .Select(fix => new { fix.CorrectText, fix.WrongText })
            .ToList()
            .Where(fix => string.Equals(fix.CorrectText.Trim(), term, StringComparison.OrdinalIgnoreCase))
            .Select(fix => fix.WrongText.Trim())
            .Where(wrong => wrong.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static string AsAPhrase(string text) =>
        $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static bool IsAParseRefusal(SqliteException refused) =>
        refused.SqliteErrorCode == 1
        && refused.Message.Contains("fts5", StringComparison.OrdinalIgnoreCase);

    private static SearchHit ReadHit(DbDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        UtcTimestamp.Parse(reader.GetString(1)),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        WireNames<SearchSource>.Parse(reader.GetString(3)),
        reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetInt32(5),
        reader.IsDBNull(6) ? null : Duration.FromMilliseconds(reader.GetInt64(6)),
        reader.IsDBNull(7) ? null : Duration.FromMilliseconds(reader.GetInt64(7)));

    internal static string TheRunThatCounts(string meeting) => $"""
        (SELECT id FROM extraction_runs
          WHERE meeting_id = {meeting} AND accepted_at IS NOT NULL
          ORDER BY max(accepted_at, coalesce(chosen_at, accepted_at)) DESC,
                   accepted_at DESC, created_at DESC, id DESC
          LIMIT 1)
        """;

    internal static string Underneath(string node) => $"""
        under.id = {node}
           OR under.parent_id = {node}
           OR under.parent_id IN (SELECT id FROM nodes WHERE parent_id = {node})
        """;

    internal static string Branches(bool snippets) => $"""
            SELECT meeting.id AS meeting_id,
                   meeting.started_at AS started_at,
                   meeting.title AS title,
                   '{TurnSource}' AS source,
                   {Snippet(snippets, "utterances_fts", 0)} AS snippet,
                   turn.ordinal AS ordinal,
                   turn.start_ms AS start_ms,
                   turn.end_ms AS end_ms,
                   bm25(utterances_fts) AS score
            FROM utterances_fts
            JOIN utterances AS turn ON turn.rowid = utterances_fts.rowid
            JOIN meetings AS meeting ON meeting.id = turn.meeting_id
            WHERE utterances_fts MATCH @query AND meeting.lifecycle_state = @active

            UNION ALL

            SELECT meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{SummarySource}',
                   {Snippet(snippets, "summaries_fts", -1)},
                   NULL,
                   NULL,
                   NULL,
                   bm25(summaries_fts)
            FROM summaries_fts
            JOIN summaries AS summary ON summary.rowid = summaries_fts.rowid
            JOIN meetings AS meeting ON meeting.id = summary.meeting_id
            WHERE summaries_fts MATCH @query
              AND meeting.lifecycle_state = @active
              AND summary.extraction_run_id = {TheRunThatCounts("meeting.id")}

            UNION ALL

            SELECT meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{MeetingSource}',
                   {Snippet(snippets, "meetings_fts", -1)},
                   NULL,
                   NULL,
                   NULL,
                   bm25(meetings_fts)
            FROM meetings_fts
            JOIN meetings AS meeting ON meeting.rowid = meetings_fts.rowid
            WHERE meetings_fts MATCH @query AND meeting.lifecycle_state = @active

            UNION ALL

            SELECT DISTINCT
                   meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{NodeSource}',
                   {Snippet(snippets, "nodes_fts", 0)},
                   NULL,
                   NULL,
                   NULL,
                   bm25(nodes_fts)
            FROM nodes_fts
            JOIN nodes AS found ON found.rowid = nodes_fts.rowid
            JOIN nodes AS under ON {Underneath("found.id")}
            JOIN meeting_nodes AS filed ON filed.node_id = under.id
            JOIN meetings AS meeting ON meeting.id = filed.meeting_id
            WHERE nodes_fts MATCH @query AND meeting.lifecycle_state = @active

            UNION ALL

            SELECT DISTINCT
                   meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{PersonSource}',
                   {Snippet(snippets, "people_fts", 0)},
                   NULL,
                   NULL,
                   NULL,
                   bm25(people_fts)
            FROM people_fts
            JOIN people AS somebody ON somebody.rowid = people_fts.rowid
            JOIN meeting_people AS named ON named.person_id = somebody.id
            JOIN meetings AS meeting ON meeting.id = named.meeting_id
            WHERE people_fts MATCH @query AND meeting.lifecycle_state = @active

            UNION ALL

            SELECT DISTINCT
                   meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{VoiceSource}',
                   {Snippet(snippets, "people_fts", 0)},
                   NULL,
                   NULL,
                   NULL,
                   bm25(people_fts)
            FROM people_fts
            JOIN people AS somebody ON somebody.rowid = people_fts.rowid
            JOIN speaker_assignments AS voice ON voice.person_id = somebody.id
            JOIN meetings AS meeting ON meeting.id = voice.meeting_id
            WHERE people_fts MATCH @query
              AND meeting.lifecycle_state = @active
              AND EXISTS (SELECT 1 FROM utterances AS said
                           WHERE said.meeting_id = voice.meeting_id
                             AND said.speaker_label = voice.speaker_label)

            UNION ALL

            SELECT meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{DecisionSource}',
                   {Snippet(snippets, "decisions_fts", 0)},
                   settled.utterance_ordinal,
                   settled.start_ms,
                   settled.end_ms,
                   bm25(decisions_fts)
            FROM decisions_fts
            JOIN decisions AS settled ON settled.rowid = decisions_fts.rowid
            JOIN meetings AS meeting ON meeting.id = settled.meeting_id
            WHERE decisions_fts MATCH @query
              AND meeting.lifecycle_state = @active
              AND settled.extraction_run_id = {TheRunThatCounts("meeting.id")}

            UNION ALL

            SELECT meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{ActionSource}',
                   {Snippet(snippets, "action_items_fts", 0)},
                   todo.utterance_ordinal,
                   todo.start_ms,
                   todo.end_ms,
                   bm25(action_items_fts)
            FROM action_items_fts
            JOIN action_items AS todo ON todo.rowid = action_items_fts.rowid
            JOIN meetings AS meeting ON meeting.id = todo.meeting_id
            WHERE action_items_fts MATCH @query
              AND meeting.lifecycle_state = @active
              AND todo.extraction_run_id = {TheRunThatCounts("meeting.id")}

            UNION ALL

            SELECT meeting.id,
                   meeting.started_at,
                   meeting.title,
                   '{QuestionSource}',
                   {Snippet(snippets, "open_questions_fts", 0)},
                   asked.utterance_ordinal,
                   asked.start_ms,
                   asked.end_ms,
                   bm25(open_questions_fts)
            FROM open_questions_fts
            JOIN open_questions AS asked ON asked.rowid = open_questions_fts.rowid
            JOIN meetings AS meeting ON meeting.id = asked.meeting_id
            WHERE open_questions_fts MATCH @query
              AND meeting.lifecycle_state = @active
              AND asked.extraction_run_id = {TheRunThatCounts("meeting.id")}
        """;

    private static string Snippet(bool wanted, string index, int column) =>
        wanted ? $"snippet({index}, {column}, '', '', '…', {SnippetTokens})" : "''";

    private static string Sql { get; } = $"""
        SELECT * FROM (
        SELECT *, ROW_NUMBER() OVER (
                      PARTITION BY source ORDER BY score, started_at DESC, ordinal, meeting_id, snippet) AS place
        FROM (
            {Branches(true)}
        )
        )
        ORDER BY place, score, started_at DESC, source, ordinal, meeting_id, snippet
        LIMIT @limit;
        """;
}
