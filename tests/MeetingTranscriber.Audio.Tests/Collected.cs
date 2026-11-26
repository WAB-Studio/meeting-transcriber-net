using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Tests;

internal sealed class Collected : IAlignedAudio
{
    private readonly List<short> interleaved = [];

    internal int Frames => interleaved.Count / CapturedAudio.ChannelCount;

    public void Write(ReadOnlySpan<short> frames) => interleaved.AddRange(frames);

    internal float At(AudioChannel channel, int frame) =>
        Loudness.Of(interleaved[(frame * CapturedAudio.ChannelCount) + CapturedAudio.IndexOf(channel)]);

    internal float Loudest(AudioChannel channel, double fromSeconds, double toSeconds)
    {
        var peak = 0f;
        for (var frame = Frame(fromSeconds); frame < Math.Min(Frame(toSeconds), Frames); frame++)
        {
            peak = MathF.Max(peak, MathF.Abs(At(channel, frame)));
        }

        return peak;
    }

    internal double? OnsetAfter(AudioChannel channel, double fromSeconds)
    {
        for (var frame = Frame(fromSeconds); frame < Frames; frame++)
        {
            if (MathF.Abs(At(channel, frame)) > Loudness.Loud)
            {
                return frame / (double)CapturedAudio.SampleRate;
            }
        }

        return null;
    }

    internal int? FirstDifferenceFrom(Collected other)
    {
        ArgumentNullException.ThrowIfNull(other);

        for (var frame = 0; frame < Math.Min(Frames, other.Frames); frame++)
        {
            for (var channel = 0; channel < CapturedAudio.ChannelCount; channel++)
            {
                var at = (frame * CapturedAudio.ChannelCount) + channel;
                if (interleaved[at] != other.interleaved[at])
                {
                    return frame;
                }
            }
        }

        return Frames == other.Frames ? null : Math.Min(Frames, other.Frames);
    }

    private static int Frame(double seconds) => Math.Max(0, (int)(seconds * CapturedAudio.SampleRate));
}
