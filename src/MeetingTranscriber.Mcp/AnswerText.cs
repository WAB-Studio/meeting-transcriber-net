using System.Text;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Mcp;

internal sealed record AnswerPage(string Text, int Rows, bool More);

// Corpus rows as the text an agent reads: blocks of `key: value` lines, every value one line so a
// key always starts a line. A transcript's source_sha256 is the response its turns came from; a
// statement's is the artifact its quote came from, which differs once a meeting is re-transcribed.
internal static class AnswerText
{
    internal const int MostRows = 200;

    // Bytes, not tokens: a page stops at the last whole row that fits.
    internal const int MostBytes = 65_536;

    // Paging re-reads everything up to the page, so past this the question should be narrowed.
    internal const int MostRowsSkipped = 100_000;

    internal const string Nothing = "none";

    private static readonly string Break = Environment.NewLine + Environment.NewLine;

    // Clamped, not refused: an agent asking for a thousand wants as many as it can have.
    internal static int ClampLimit(int asked) => Math.Clamp(asked, 1, MostRows);

    internal static int CheckSkip(int saltar) => saltar switch
    {
        < 0 => throw new ToolRefusalException($"saltar is {saltar}. It counts rows already read, so it is never negative."),
        > MostRowsSkipped => throw new ToolRefusalException(
            $"saltar is {saltar}, past the {MostRowsSkipped} rows any answer here can be paged "
            + "through. Narrow the question instead."),
        _ => saltar,
    };

    internal static string Meeting(Meeting meeting, string? transcribedFrom) =>
        $"""
        meeting_id: {meeting.Id}
        started_at: {meeting.StartedAt}
        source_sha256: {transcribedFrom ?? Nothing}
        title: {OneLine(meeting.Title)}
        """;

    // No hash: a hit is a pointer to a meeting, not a quotation.
    internal static string Hit(SearchHit hit)
    {
        var anchor = hit is { Ordinal: { } ordinal, Start: { } start }
            ? $"""

                utterance_ordinal: {ordinal}
                at_ms: {start.Milliseconds}
                """
            : string.Empty;

        return $"""
            meeting_id: {hit.MeetingId}
            started_at: {hit.StartedAt}
            found_in: {WireNames<SearchSource>.Of(hit.Source)}
            title: {OneLine(hit.Title)}{anchor}
            snippet: {OneLine(hit.Snippet)}
            """;
    }

    internal static string Turn(Turn turn, string? speakerName) =>
        $"""
        utterance_ordinal: {turn.Ordinal}
        at_ms: {turn.Start.Milliseconds}
        speaker: {turn.SpeakerLabel}
        speaker_name: {speakerName ?? Nothing}
        says: {OneLine(turn.Text)}
        """;

    internal static string Insight(Insight thing, string? speakerName) =>
        Anchor(thing.Kind, thing.TurnOrdinal, thing.At, thing.SpeakerLabel, speakerName, thing.Says);

    internal static string Statement(Statement statement) =>
        $"""
        meeting_id: {statement.MeetingId}
        started_at: {statement.StartedAt}
        title: {OneLine(statement.Title)}
        {Anchor(statement.Kind, statement.TurnOrdinal, statement.At, statement.SpeakerLabel, statement.SpeakerName, statement.Says)}
        source_sha256: {statement.SourceSha256}
        quoted: {OneLine(statement.Quoted)}
        """;

    internal static string Label(LabelPath path) =>
        $"""
        node_id: {path.Deepest.Id}
        name: {OneLine(path.Deepest.Name)}
        kind: project
        path: {Path(path)}
        inside: {path.Deepest.ParentId?.ToString() ?? Nothing}
        """;

    internal static string Type(MeetingType type) =>
        $"""
        node_id: {type.Id}
        name: {OneLine(type.Name)}
        kind: type
        """;

    // What a meeting is filed under: its projects as paths, then its types.
    internal static string Filing(IReadOnlyList<LabelPath> projects, IReadOnlyList<string> types) =>
        $"""
        projects: {(projects.Count == 0 ? Nothing : string.Join("; ", projects.Select(Path)))}
        types: {(types.Count == 0 ? Nothing : OneLine(string.Join(", ", types)))}
        """;

    private static string Path(LabelPath path) => OneLine(string.Join(" › ", path.Names));

    // Header, a count line, then as many rows as were asked for and fit in MostBytes. `rows` holds
    // one past the page when there is more (the limit is in SQL), so the total is never known.
    // `skipped` is null for an answer with no saltar, which must come back whole or be refused.
    internal static AnswerPage Paginate(string? header, string what, IReadOnlyList<string> rows, int? skipped, int wanted)
    {
        var headerBytes = header is null ? 0 : Encoding.UTF8.GetByteCount(header) + Break.Length;
        var offered = Math.Min(rows.Count, wanted);

        // Budgeted for the longest count line, so the real one can only be shorter.
        var budget = MostBytes - headerBytes - Encoding.UTF8.GetByteCount(CountLine(offered, what, more: true, skipped) + Break);

        if (budget <= 0)
        {
            throw new ToolRefusalException(
                $"What this meeting is about takes {headerBytes} of the {MostBytes} bytes "
                + "one answer may be, leaving no room for a row, so it is not sent.");
        }

        var taken = 0;
        var used = 0;
        while (taken < offered)
        {
            var next = Encoding.UTF8.GetByteCount(rows[taken]) + (taken == 0 ? 0 : Break.Length);
            if (used + next > budget)
            {
                break;
            }

            used += next;
            taken++;
        }

        if (skipped is null && taken < offered)
        {
            throw new ToolRefusalException(
                $"The {what} around this one do not fit in one answer ({MostBytes} bytes). "
                + "Open them with leer_turnos, which pages.");
        }

        // Named by position, or an agent would ask again at the same place for ever.
        if (taken == 0 && offered > 0)
        {
            throw new ToolRefusalException(
                $"The {what} row at position {skipped} is {Encoding.UTF8.GetByteCount(rows[0])} bytes, "
                + $"more than the {budget} one answer has room for after what it says first, so it is "
                + $"not sent. Ask again with saltar: {skipped + 1} to read past it.");
        }

        var more = rows.Count > taken;
        var count = CountLine(taken, what, more, skipped);
        var body = taken == 0 ? count : count + Break + string.Join(Break, rows.Take(taken));

        return new AnswerPage(header is null ? body : header + Break + body, taken, more);
    }

    private static string CountLine(int taken, string what, bool more, int? skipped) => more
        ? $"{taken} {what}, and there are more — ask again with saltar: {skipped + taken}, or narrow the question."
        : $"{taken} {what}.";

    private static string Anchor(InsightKind kind, int ordinal, Duration at, string speaker, string? speakerName, string says) =>
        $"""
        kind: {WireNames<InsightKind>.Of(kind)}
        utterance_ordinal: {ordinal}
        at_ms: {at.Milliseconds}
        speaker: {speaker}
        speaker_name: {speakerName ?? Nothing}
        says: {OneLine(says)}
        """;

    private static string OneLine(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Nothing : value.ReplaceLineEndings(" ").Trim();
}
