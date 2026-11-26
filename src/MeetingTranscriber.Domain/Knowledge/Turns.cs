using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public readonly record struct SpeechSegment(
    Duration Start,
    Duration End,
    AudioChannel? Channel,
    string SpeakerLabel,
    string Text,
    double? Confidence = null);

public sealed record Turn(
    int Ordinal,
    Duration Start,
    Duration End,
    AudioChannel? Channel,
    string SpeakerLabel,
    string Text,
    double? Confidence = null);

public static class Turns
{
    public static Duration MaxSilence => Duration.FromMilliseconds(2_000);

    public static IReadOnlyList<Turn> Group(IEnumerable<SpeechSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        var turns = new List<Turn>();
        var certainty = new List<Certainty>();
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

    private static bool Continues(Turn turn, SpeechSegment segment) =>
        turn.Channel == segment.Channel
        && string.Equals(turn.SpeakerLabel, segment.SpeakerLabel, StringComparison.Ordinal)
        && segment.Start <= turn.End + MaxSilence;
}
