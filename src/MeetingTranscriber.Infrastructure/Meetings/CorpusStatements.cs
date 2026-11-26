using System.Data.Common;
using System.Text;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record Statement(
    Guid MeetingId,
    UtcTimestamp StartedAt,
    string? Title,
    InsightKind Kind,
    string Says,
    int TurnOrdinal,
    Duration At,
    string Quoted,
    string SpeakerLabel,
    string SourceSha256,
    string? SpeakerName);

public static class CorpusStatements
{
    private static readonly string Active = WireNames<LifecycleState>.Of(LifecycleState.Active);

    public static IReadOnlyList<Statement> Of(
        CorpusDbContext context, InsightKind kind, UtcTimestamp? from, UtcTimestamp? to, int limit)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var window = new StringBuilder();

        if (from is not null)
        {
            window.Append(" AND meeting.started_at >= @from");
        }

        if (to is not null)
        {
            window.Append(" AND meeting.started_at < @to");
        }

        return RawSql.Rows(context, Sql(kind, window.ToString()), Read(kind), command =>
        {
            RawSql.Bind(command, "@active", Active);
            RawSql.Bind(command, "@limit", limit);

            if (from is { } earliest)
            {
                RawSql.Bind(command, "@from", earliest);
            }

            if (to is { } latest)
            {
                RawSql.Bind(command, "@to", latest);
            }
        });
    }

    public static IReadOnlyList<Statement> Under(CorpusDbContext context, Guid node, int limit)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        if (!context.Nodes.Any(row => row.Id == node))
        {
            throw new ClassificationException($"This corpus holds no node {node}.");
        }

        return RawSql.Rows(context, UnderSql(), ReadUnder, command =>
        {
            RawSql.Bind(command, "@active", Active);
            RawSql.Bind(command, "@limit", limit);
            RawSql.Bind(command, "@node", node);
        });
    }

    private static (string Table, string Says) StoredIn(InsightKind kind) => kind switch
    {
        InsightKind.Decision => ("decisions", "statement"),
        InsightKind.Action => ("action_items", "statement"),
        InsightKind.Question => ("open_questions", "question"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no fourth section."),
    };

    private static string Sql(InsightKind kind, string window) =>
        $"""
        {OneSection(kind, extraColumns: "", extraWhere: window)}
        ORDER BY meeting.started_at DESC, meeting.id, said.utterance_ordinal, said.ordinal
        LIMIT @limit;
        """;

    private static string OneSection(InsightKind kind, string extraColumns, string extraWhere)
    {
        var (table, says) = StoredIn(kind);

        return $"""
            SELECT meeting.id                   AS meeting_id,
                   meeting.started_at           AS started_at,
                   meeting.title                AS title,
                   said.{says}                  AS says,
                   said.utterance_ordinal       AS utterance_ordinal,
                   said.start_ms                AS at_ms,
                   said.quoted_text             AS quoted,
                   said.speaker_label           AS speaker_label,
                   said.source_artifact_sha256  AS source_sha256,
                   (SELECT people.display_name
                      FROM speaker_assignments
                      JOIN people ON people.id = speaker_assignments.person_id
                     WHERE speaker_assignments.meeting_id = said.meeting_id
                       AND speaker_assignments.speaker_label = said.speaker_label) AS speaker_name{extraColumns}
            FROM {table} AS said
            JOIN meetings AS meeting ON meeting.id = said.meeting_id
            WHERE meeting.lifecycle_state = @active
              AND said.extraction_run_id = {CorpusSearch.TheRunThatCounts("meeting.id")}{extraWhere}
            """;
    }

    private static Func<DbDataReader, Statement> Read(InsightKind kind) => reader => Row(reader, kind);

    private static Statement Row(DbDataReader reader, InsightKind kind) => new(
        Guid.Parse(reader.GetString(0)),
        UtcTimestamp.Parse(reader.GetString(1)),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        kind,
        reader.GetString(3),
        reader.GetInt32(4),
        Duration.FromMilliseconds(reader.GetInt64(5)),
        reader.GetString(6),
        reader.GetString(7),
        reader.GetString(8),
        reader.IsDBNull(9) ? null : reader.GetString(9));

    private static string UnderSql()
    {
        var exists = $"""

              AND EXISTS (SELECT 1
                            FROM nodes AS under
                            JOIN meeting_nodes AS filed ON filed.node_id = under.id
                           WHERE filed.meeting_id = meeting.id
                             AND ({CorpusSearch.Underneath("@node")}))
            """;

        var arms = Enum.GetValues<InsightKind>().Select(kind =>
            OneSection(
                kind,
                extraColumns: $", {(int)kind} AS kind_rank, said.ordinal AS ordinal",
                extraWhere: exists));

        return $"""
            SELECT * FROM ( {string.Join(" UNION ALL ", arms)} )
            ORDER BY started_at, meeting_id, at_ms, kind_rank, utterance_ordinal, says, ordinal
            LIMIT @limit;
            """;
    }

    private static Statement ReadUnder(DbDataReader reader) => Row(reader, (InsightKind)reader.GetInt32(10));
}
