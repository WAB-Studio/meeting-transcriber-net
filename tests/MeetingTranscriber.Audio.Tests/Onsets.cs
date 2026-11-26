using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Tests;

internal sealed class Onsets : IAlignedAudio
{
    private const int QuietFrames = CapturedAudio.SampleRate / 10;

    private readonly List<double>[] found =
        [.. Enumerable.Range(0, CapturedAudio.ChannelCount).Select(_ => new List<double>())];

    private readonly int[] quiet = new int[CapturedAudio.ChannelCount];

    private long frames;

    internal Onsets()
    {
        Array.Fill(quiet, QuietFrames);
    }

    internal long Frames => frames;

    internal IReadOnlyList<double> On(AudioChannel channel) => found[CapturedAudio.IndexOf(channel)];

    public void Write(ReadOnlySpan<short> interleaved)
    {
        for (var frame = 0; frame < interleaved.Length / CapturedAudio.ChannelCount; frame++)
        {
            for (var channel = 0; channel < CapturedAudio.ChannelCount; channel++)
            {
                if (Loudness.IsLoud(interleaved[(frame * CapturedAudio.ChannelCount) + channel]))
                {
                    if (quiet[channel] >= QuietFrames)
                    {
                        found[channel].Add((frames + frame) / (double)CapturedAudio.SampleRate);
                    }

                    quiet[channel] = 0;
                }
                else
                {
                    quiet[channel]++;
                }
            }
        }

        frames += interleaved.Length / CapturedAudio.ChannelCount;
    }
}
