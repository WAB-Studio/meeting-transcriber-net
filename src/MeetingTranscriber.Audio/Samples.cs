using System.Buffers.Binary;

namespace MeetingTranscriber.Audio;

// The two sample formats this build reads (what WASAPI's mix format and the interchange WAV are):
// 32-bit float and 16-bit PCM. Non-finite samples count as silence, so one NaN cannot poison a mix.
public static class Samples
{
    internal delegate float Reader(ReadOnlySpan<byte> sample);

    public static int FramesIn(int bytes, StreamFormat format) => bytes / (format.BytesPerSample * format.Channels);

    public static void ToMono(ReadOnlySpan<byte> block, StreamFormat format, Span<float> mono)
    {
        var read = ReaderFor(format);
        var width = format.BytesPerSample;
        var channels = format.Channels;
        var frames = FramesIn(block.Length, format);

        for (var frame = 0; frame < frames; frame++)
        {
            var offset = frame * width * channels;
            var sum = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                var sample = read(block.Slice(offset + (channel * width), width));
                sum += float.IsFinite(sample) ? sample : 0f;
            }

            mono[frame] = sum / channels;
        }
    }

    public static void ToPcm16(ReadOnlySpan<float> mono, Span<short> pcm)
    {
        for (var index = 0; index < mono.Length; index++)
        {
            var sample = mono[index];
            pcm[index] = float.IsFinite(sample)
                ? (short)Math.Clamp(MathF.Round(sample * short.MaxValue), short.MinValue, short.MaxValue)
                : (short)0;
        }
    }

    internal static Reader ReaderFor(StreamFormat format) => (format.Encoding, format.BitsPerSample) switch
    {
        (SampleEncoding.IeeeFloat, 32) => sample => BinaryPrimitives.ReadSingleLittleEndian(sample),
        (SampleEncoding.Pcm, 16) => sample => BinaryPrimitives.ReadInt16LittleEndian(sample) / -(float)short.MinValue,
        _ => throw new AudioCaptureException($"This build cannot read {format}."),
    };
}
