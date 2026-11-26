using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record CorrectionMark(int Start, int Length, string Before, string After);

public sealed record MarkedText(string Text, IReadOnlyList<CorrectionMark> Marks);

public sealed record MarkedTurn(Turn Turn, IReadOnlyList<CorrectionMark> Marks);

public sealed record CorrectionSeen(string Before, string After, int Times);

public static class CorrectionMarks
{
    public static IReadOnlyList<CorrectionSeen> Seen(IEnumerable<MarkedTurn> turns)
    {
        ArgumentNullException.ThrowIfNull(turns);

        return
        [
            .. turns
                .SelectMany(turn => turn.Marks)
                .GroupBy(mark => (Before: mark.Before.ToUpperInvariant(), mark.After))
                .Select(group => new CorrectionSeen(group.First().Before, group.Key.After, group.Count()))
                .OrderByDescending(seen => seen.Times)
                .ThenBy(seen => seen.After, StringComparer.Ordinal),
        ];
    }
}
