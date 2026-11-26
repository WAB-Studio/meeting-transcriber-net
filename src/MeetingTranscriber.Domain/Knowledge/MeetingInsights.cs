using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public enum InsightKind
{
    Decision = 1,

    Action = 2,

    Question = 3,
}

public sealed record Insight(
    InsightKind Kind,
    string Says,
    Duration At,
    int TurnOrdinal,
    string Quoted,
    string SpeakerLabel);

public sealed record InsightAuthors(
    string? Transcriber,
    UtcTimestamp? TranscribedAt,
    string? Summariser,
    UtcTimestamp? SummarisedAt)
{
    public static InsightAuthors None { get; } = new(null, null, null, null);
}

public sealed record SummaryVersion(Guid RunId, string WrittenBy, UtcTimestamp AcceptedAt, bool IsShown);

public sealed record MeetingInsights(
    string? Abstract,
    IReadOnlyList<Insight> Things,
    InsightAuthors Wrote)
{
    public string? Body { get; init; }

    public static MeetingInsights Empty { get; } = new(null, [], InsightAuthors.None);

    public static IReadOnlyList<Insight> InSpokenOrder(IEnumerable<Insight> things)
    {
        ArgumentNullException.ThrowIfNull(things);

        return [.. things
            .OrderBy(thing => thing.At.Milliseconds)
            .ThenBy(thing => thing.Kind)
            .ThenBy(thing => thing.TurnOrdinal)
            .ThenBy(thing => thing.Says, StringComparer.Ordinal)];
    }

    public IReadOnlyList<Insight> Of(InsightKind kind) =>
        [.. Things.Where(thing => thing.Kind == kind)];

    public IReadOnlyList<Duration> Markers =>
        [.. Things.Select(thing => thing.At)];
}
