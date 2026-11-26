using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public sealed record AssignedVoice(string Label, Guid PersonId, string PersonName, SpeakerAssignmentSource By);

public sealed record HeardAlone(Duration From, Duration To);

public sealed record Voice(
    string Label,
    bool IsTheMicrophonesOwn,
    int Number,
    int TurnsSaid,
    Turn Quoted,
    HeardAlone? Alone,
    IReadOnlyList<HeardAlone> OtherStretches,
    Guid? PersonId,
    string? PersonName,
    bool SettledByTheRecording);

public sealed record WhoIsWho(IReadOnlyList<Voice> Voices)
{
    public static Duration LongestClip { get; } = Duration.FromMilliseconds(15_000);

    public static int MostClipsOfOneVoice { get; } = 3;

    public static WhoIsWho Of(
        SourceProfile profile, IReadOnlyList<Turn> turns, IReadOnlyList<AssignedVoice> assigned)
    {
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(assigned);

        var segments = turns
            .Select(turn => new SpeechSegment(
                turn.Start, turn.End, turn.Channel, turn.SpeakerLabel, turn.Text, turn.Confidence))
            .ToArray();

        var mine = Speakers.Resolve(profile, segments).Mine;
        var byLabel = assigned.ToDictionary(voice => voice.Label, StringComparer.Ordinal);

        var ordered = new List<string>();
        if (mine is not null && turns.Any(turn => string.Equals(turn.SpeakerLabel, mine, StringComparison.Ordinal)))
        {
            ordered.Add(mine);
        }

        foreach (var turn in turns)
        {
            if (!string.Equals(turn.SpeakerLabel, mine, StringComparison.Ordinal)
                && !ordered.Contains(turn.SpeakerLabel, StringComparer.Ordinal))
            {
                ordered.Add(turn.SpeakerLabel);
            }
        }

        var voices = new List<Voice>();
        var number = 0;

        foreach (var label in ordered)
        {
            var said = turns.Where(turn => string.Equals(turn.SpeakerLabel, label, StringComparison.Ordinal))
                .ToArray();
            var longestTurn = said
                .OrderByDescending(turn => turn.End.Milliseconds - turn.Start.Milliseconds)
                .ThenBy(turn => turn.Ordinal)
                .First();

            var others = turns
                .Where(turn => !string.Equals(turn.SpeakerLabel, label, StringComparison.Ordinal))
                .ToArray();
            var pieces = SoloPieces(said, others);
            var stretch = Longest(pieces);

            var quoted = stretch?.Turn ?? longestTurn;
            var alone = stretch is { } found
                ? new HeardAlone(found.Start, Offered(found.Start, found.End))
                : null;
            IReadOnlyList<HeardAlone> further = alone is { } main && main.To - main.From < LongestClip
                ? OtherStretchesOf(pieces, stretch!.Value)
                : [];

            var isMine = string.Equals(label, mine, StringComparison.Ordinal);
            byLabel.TryGetValue(label, out var settled);

            voices.Add(new Voice(
                label,
                isMine,
                isMine ? 0 : ++number,
                said.Length,
                quoted,
                alone,
                further,
                settled?.PersonId,
                settled?.PersonName,
                settled?.By is SpeakerAssignmentSource.Channel));
        }

        return new WhoIsWho(voices);
    }

    public Voice? ForLabel(string label) =>
        Voices.FirstOrDefault(voice => string.Equals(voice.Label, label, StringComparison.Ordinal));

    public string? NameOf(string label) => ForLabel(label)?.PersonName;

    private static List<(Turn Turn, Duration Start, Duration End)> SoloPieces(
        IReadOnlyList<Turn> mine, IReadOnlyList<Turn> others)
    {
        var pieces = new List<(Turn Turn, Duration Start, Duration End)>();

        foreach (var turn in mine)
        {
            foreach (var (start, end) in Alone(turn.Start, turn.End, others))
            {
                pieces.Add((turn, start, end));
            }
        }

        return pieces;
    }

    private static (Turn Turn, Duration Start, Duration End)? Longest(
        IReadOnlyList<(Turn Turn, Duration Start, Duration End)> pieces)
    {
        (Turn Turn, Duration Start, Duration End)? longest = null;

        foreach (var (turn, start, end) in pieces)
        {
            var length = end - start;

            if (longest is not { } current
                || length > current.End - current.Start
                || (length == current.End - current.Start && start < current.Start))
            {
                longest = (turn, start, end);
            }
        }

        return longest;
    }

    private static HeardAlone[] OtherStretchesOf(
        IReadOnlyList<(Turn Turn, Duration Start, Duration End)> pieces,
        (Turn Turn, Duration Start, Duration End) main)
    {
        var earliest = pieces.MinBy(piece => piece.Start.Milliseconds);

        return pieces
            .Where(piece => piece.Turn.Ordinal != main.Turn.Ordinal && piece.Start != earliest.Start)
            .GroupBy(piece => piece.Turn.Ordinal)
            .Select(group => group
                .OrderByDescending(piece => (piece.End - piece.Start).Milliseconds)
                .ThenBy(piece => piece.Start.Milliseconds)
                .First())
            .OrderByDescending(piece => (piece.End - piece.Start).Milliseconds)
            .ThenBy(piece => piece.Start.Milliseconds)
            .Take(MostClipsOfOneVoice - 1)
            .OrderBy(piece => piece.Start.Milliseconds)
            .Select(piece => new HeardAlone(piece.Start, Offered(piece.Start, piece.End)))
            .ToArray();
    }

    private static IEnumerable<(Duration Start, Duration End)> Alone(
        Duration start, Duration end, IReadOnlyList<Turn> others)
    {
        var pieces = new List<(Duration Start, Duration End)> { (start, end) };

        foreach (var other in others)
        {
            if (other.End <= start || other.Start >= end || pieces.Count == 0)
            {
                continue;
            }

            var next = new List<(Duration Start, Duration End)>();

            foreach (var piece in pieces)
            {
                if (other.End <= piece.Start || other.Start >= piece.End)
                {
                    next.Add(piece);
                    continue;
                }

                if (other.Start > piece.Start)
                {
                    next.Add((piece.Start, other.Start));
                }

                if (other.End < piece.End)
                {
                    next.Add((other.End, piece.End));
                }
            }

            pieces = next;
        }

        return pieces;
    }

    private static Duration Offered(Duration start, Duration end)
    {
        var length = end - start;
        return start + (length > LongestClip ? LongestClip : length);
    }
}
