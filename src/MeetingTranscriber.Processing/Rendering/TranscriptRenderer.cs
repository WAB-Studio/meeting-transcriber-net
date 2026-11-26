using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record TranscriptHeader(
    Guid MeetingId,
    UtcTimestamp StartedAt,
    string Language,
    string? Title,
    string? Context,
    IReadOnlyDictionary<string, string> Names,
    IReadOnlyList<TerminologyCorrection> Corrections)
{
    public IReadOnlyDictionary<Guid, int> NodeDepths { get; init; } = new Dictionary<Guid, int>();
}

public sealed record RenderedTranscript(string Markdown, string Jsonl);

public static class TranscriptRenderer
{
    private static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public static RenderedTranscript Render(TranscriptHeader header, IReadOnlyList<Turn> turns)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(turns);

        return new RenderedTranscript(Markdown(header, turns), Jsonl(header, turns));
    }

    private static string Markdown(TranscriptHeader header, IReadOnlyList<Turn> turns)
    {
        var markdown = new StringBuilder();
        markdown.Append("---\n");
        markdown.Append(CultureInfo.InvariantCulture, $"meeting: {header.MeetingId}\n");
        markdown.Append(CultureInfo.InvariantCulture, $"started_at: {header.StartedAt}\n");
        markdown.Append(CultureInfo.InvariantCulture, $"language: {header.Language}\n");
        markdown.Append(CultureInfo.InvariantCulture, $"turns: {turns.Count}\n");
        Frontmatter(markdown, "title", header.Title, header);
        Frontmatter(markdown, "context", header.Context, header);
        markdown.Append("---\n");

        foreach (var turn in turns)
        {
            markdown.Append(CultureInfo.InvariantCulture, $"\n## {Speaker(header, turn)} — {Clock(turn.Start)}\n\n");
            markdown.Append(Terminology.Apply(turn.Text, header.Corrections, header.NodeDepths));
            markdown.Append('\n');
        }

        return markdown.ToString();
    }

    private static string Jsonl(TranscriptHeader header, IReadOnlyList<Turn> turns)
    {
        var jsonl = new StringBuilder();
        foreach (var turn in turns)
        {
            jsonl.Append(JsonSerializer.Serialize(
                new
                {
                    meeting = header.MeetingId,
                    ordinal = turn.Ordinal,
                    start_ms = turn.Start.Milliseconds,
                    end_ms = turn.End.Milliseconds,
                    channel = turn.Channel is { } channel ? (int)channel : (int?)null,
                    speaker_label = turn.SpeakerLabel,
                    confidence = turn.Confidence,
                    text = Terminology.Apply(turn.Text, header.Corrections, header.NodeDepths),
                },
                Compact));
            jsonl.Append('\n');
        }

        return jsonl.ToString();
    }

    private static string Speaker(TranscriptHeader header, Turn turn) =>
        header.Names.TryGetValue(turn.SpeakerLabel, out var name) ? name : turn.SpeakerLabel;

    private static string Clock(Duration offset)
    {
        var span = TimeSpan.FromMilliseconds(offset.Milliseconds);
        return span.TotalHours >= 1
            ? span.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : span.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private static void Frontmatter(StringBuilder markdown, string key, string? value, TranscriptHeader header)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var corrected = Terminology.Apply(value, header.Corrections, header.NodeDepths);
        markdown.Append(CultureInfo.InvariantCulture, $"{key}: {JsonSerializer.Serialize(corrected, Compact)}\n");
    }
}
