using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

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
