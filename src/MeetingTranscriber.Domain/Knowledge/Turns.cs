using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

// The only thing that decides where a turn ends. Citations anchor on a turn's ordinal, so
// projecting the same response twice must give the same turns.
public static class Turns
{
    // Measured on the fixtures: pauses inside one person's sentence sit at 0.7 s median and 1.3 s
    // at the third quartile; 2 s is where the top decile begins. Without a limit, a meeting where
    // one side never interrupts collapses into a single turn.
    public static readonly Duration MaxSilence = Duration.FromMilliseconds(2_000);

    public static IReadOnlyList<Turn> Group(IEnumerable<SpeechSegment> segments)
    {
        var turns = new List<Turn>();
        var certainty = new List<Certainty>();

        // A multichannel response comes back grouped by channel; sorting rebuilds the
        // conversation, and the tiebreakers keep ordinals identical however segments arrived.
        var ordered = segments
            .Where(segment => !string.IsNullOrWhiteSpace(segment.Text))
            .OrderBy(segment => segment.Start)
            .ThenBy(segment => segment.Channel)
            .ThenBy(segment => segment.SpeakerLabel, StringComparer.Ordinal)
            .ThenBy(segment => segment.End)
            .ThenBy(segment => segment.Text, StringComparer.Ordinal);

        foreach (var segment in ordered)
        {
            var text = segment.Text.Trim();
            if (turns is [.., var previous] && Continues(previous, segment))
            {
                turns[^1] = previous with
                {
                    End = previous.End > segment.End ? previous.End : segment.End,
                    Text = $"{previous.Text} {text}",
                };
                certainty[^1] = certainty[^1].And(segment);
                continue;
            }

            turns.Add(new Turn(
                turns.Count,
                segment.Start,
                segment.End,
                segment.Channel,
                segment.SpeakerLabel,
                text));
            certainty.Add(default(Certainty).And(segment));
        }

        for (var ordinal = 0; ordinal < turns.Count; ordinal++)
        {
            turns[ordinal] = turns[ordinal] with { Confidence = certainty[ordinal].Mean };
        }

        return turns;
    }

    // Confidence weighted by each part's length, so a doubtful half-second does not drag down a
    // minute of clear speech. Parts the response said nothing about are left out, not counted as 0.
    private readonly record struct Certainty(double Weighted, long Milliseconds, double Total, int Parts)
    {
        public double? Mean => Parts is 0
            ? null
            : Milliseconds > 0 ? Weighted / Milliseconds : Total / Parts;

        public Certainty And(SpeechSegment segment)
        {
            if (segment.Confidence is not { } confidence)
            {
                return this;
            }

            var length = segment.End.Milliseconds - segment.Start.Milliseconds;
            return new Certainty(
                Weighted + (confidence * length),
                Milliseconds + length,
                Total + confidence,
                Parts + 1);
        }
    }

    // Speaker 0 of the loopback and speaker 0 of the microphone are two people, so the channel
    // has to match as well as the label.
    private static bool Continues(Turn turn, SpeechSegment segment) =>
        turn.Channel == segment.Channel
        && string.Equals(turn.SpeakerLabel, segment.SpeakerLabel, StringComparison.Ordinal)
        && segment.Start <= turn.End + MaxSilence;
}
