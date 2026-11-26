using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Processing.Deepgram;

public sealed record LiveAudio(FileInfo File, SourceProfile Profile, Duration Length);

public sealed record LiveVerdict(
    int Turns, IReadOnlyList<string> Broken, IReadOnlyList<string> WorthSaying)
{
    public bool Held => Broken.Count == 0;
}

public static class LiveInvariants
{
    private static readonly Duration Slack = Duration.FromSeconds(1);

    public static LiveVerdict Of(DeepgramTranscript answered, LiveAudio sent)
    {
        ArgumentNullException.ThrowIfNull(answered);
        ArgumentNullException.ThrowIfNull(sent);

        var broken = new List<string>();
        var turns = Turns.Group(answered.Segments);

        if (Difference(answered.Audio, sent.Length) > Slack)
        {
            broken.Add(
                $"the response says the audio is {answered.Audio} and '{sent.File.Name}' is "
                + $"{sent.Length}. That is not this file.");
        }

        var beyond = answered.Segments
            .Where(segment => segment.End > sent.Length + Slack)
            .ToArray();
        if (beyond.Length > 0)
        {
            broken.Add(
                $"{beyond.Length} utterance(s) end after the audio does: the last ends at "
                + $"{beyond.Max(segment => segment.End)} and '{sent.File.Name}' is {sent.Length}.");
        }

        if (answered.Segments.All(segment => string.IsNullOrWhiteSpace(segment.Text)))
        {
            broken.Add(
                $"nothing was heard at all in {sent.Length} of audio. The usual cause is asking "
                + "for the wrong language.");
        }

        return new LiveVerdict(
            turns.Count,
            broken,
            [
                .. answered.SilentChannels.Select(channel =>
                    $"channel {channel.Index} ({Position(channel.Channel)}) carried nobody. It was "
                    + "transcribed and it was charged for; the usual cause is asking for the wrong "
                    + "language."),
            ]);
    }

    private static Duration Difference(Duration one, Duration other) =>
        one > other ? one - other : other - one;

    private static string Position(AudioChannel? channel) => channel switch
    {
        AudioChannel.Loopback => "the loopback",
        AudioChannel.Microphone => "the microphone",
        _ => "the single track",
    };
}
