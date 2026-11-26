namespace MeetingTranscriber.Domain.Audio;

public static class CapturedAudio
{
    public const int ChannelCount = 2;

    public const int SampleRate = 16_000;

    public const int BitsPerSample = 16;

    public const SourceProfile Profile = SourceProfile.Multichannel;

    public static int IndexOf(AudioChannel channel)
    {
        if (channel is not (AudioChannel.Loopback or AudioChannel.Microphone))
        {
            throw new AudioContractException($"Unknown audio channel '{channel}'.");
        }

        return (int)channel;
    }

    public static AudioChannel ChannelAt(int index)
    {
        var channel = (AudioChannel)index;
        if (channel is not (AudioChannel.Loopback or AudioChannel.Microphone))
        {
            throw new AudioContractException($"There is no audio channel at index {index}.");
        }

        return channel;
    }

    public static short[] Interleave(ReadOnlySpan<short> loopback, ReadOnlySpan<short> microphone)
    {
        if (loopback.Length != microphone.Length)
        {
            throw new AudioContractException(
                $"Both sources need the same number of samples, got {loopback.Length} and {microphone.Length}.");
        }

        var loopbackIndex = IndexOf(AudioChannel.Loopback);
        var microphoneIndex = IndexOf(AudioChannel.Microphone);
        var interleaved = new short[loopback.Length * ChannelCount];
        for (var frame = 0; frame < loopback.Length; frame++)
        {
            var start = frame * ChannelCount;
            interleaved[start + loopbackIndex] = loopback[frame];
            interleaved[start + microphoneIndex] = microphone[frame];
        }

        return interleaved;
    }

    public static short[] Deinterleave(ReadOnlySpan<short> interleaved, AudioChannel channel)
    {
        if ((interleaved.Length % ChannelCount) != 0)
        {
            throw new AudioContractException(
                $"Interleaved stereo needs whole frames, got {interleaved.Length} samples.");
        }

        var index = IndexOf(channel);
        var samples = new short[interleaved.Length / ChannelCount];
        for (var frame = 0; frame < samples.Length; frame++)
        {
            samples[frame] = interleaved[(frame * ChannelCount) + index];
        }

        return samples;
    }
}
