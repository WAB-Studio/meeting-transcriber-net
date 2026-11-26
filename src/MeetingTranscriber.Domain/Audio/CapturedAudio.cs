namespace MeetingTranscriber.Domain.Audio;

// The only place a channel becomes a position: channel 0 is the loopback, channel 1 the
// microphone, and that index is also the channel number Deepgram reports back.
public static class CapturedAudio
{
    public const int ChannelCount = 2;

    public const int SampleRate = 16_000;

    public const int BitsPerSample = 16;

    public const SourceProfile Profile = SourceProfile.Multichannel;

    public static int IndexOf(AudioChannel channel) => (int)channel;

    public static AudioChannel ChannelAt(int index) => index is 0 or 1
        ? (AudioChannel)index
        : throw new AudioContractException($"There is no audio channel at index {index}.");

    public static short[] Interleave(ReadOnlySpan<short> loopback, ReadOnlySpan<short> microphone)
    {
        var interleaved = new short[loopback.Length * ChannelCount];
        for (var frame = 0; frame < loopback.Length; frame++)
        {
            var start = frame * ChannelCount;
            interleaved[start + IndexOf(AudioChannel.Loopback)] = loopback[frame];
            interleaved[start + IndexOf(AudioChannel.Microphone)] = microphone[frame];
        }

        return interleaved;
    }
}
