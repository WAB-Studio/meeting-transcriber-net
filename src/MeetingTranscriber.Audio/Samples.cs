using System.Buffers.Binary;

namespace MeetingTranscriber.Audio;

public static class Samples
{
    internal delegate float Reader(ReadOnlySpan<byte> sample);

    public static int FramesIn(int bytes, StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        var frame = format.BytesPerSample * format.Channels;
        if (frame <= 0 || (bytes % frame) != 0)
        {
            throw new AudioCaptureException($"A block of {bytes} bytes is not whole frames of {format}.");
        }

        return bytes / frame;
    }

    public static void ToMono(ReadOnlySpan<byte> block, StreamFormat format, Span<float> mono)
    {
        ArgumentNullException.ThrowIfNull(format);

        var frames = FramesIn(block.Length, format);
        if (mono.Length < frames)
        {
            throw new AudioCaptureException(
                $"{frames} frames do not fit in room for {mono.Length}.");
        }

        var read = ReaderFor(format);
        var width = format.BytesPerSample;
        var channels = format.Channels;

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
        if (pcm.Length < mono.Length)
        {
            throw new AudioCaptureException($"{mono.Length} samples do not fit in room for {pcm.Length}.");
        }

        for (var index = 0; index < mono.Length; index++)
        {
            var sample = mono[index];
            pcm[index] = float.IsFinite(sample)
                ? (short)Math.Clamp(MathF.Round(sample * short.MaxValue), short.MinValue, short.MaxValue)
                : (short)0;
        }
    }

    internal static Reader ReaderFor(StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        return (format.Encoding, format.BitsPerSample) switch
        {
            (SampleEncoding.IeeeFloat, 32) => sample => BinaryPrimitives.ReadSingleLittleEndian(sample),

            (SampleEncoding.Pcm, 16) => sample =>
                BinaryPrimitives.ReadInt16LittleEndian(sample) / -(float)short.MinValue,

            _ => throw new AudioCaptureException($"This build cannot read {format}."),
        };
    }
}
