namespace MeetingTranscriber.Audio.Capture;

public static class Levels
{
    public static LevelReading Peak(ReadOnlySpan<byte> block, StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        var width = format.BytesPerSample;
        if (width <= 0 || (block.Length % width) != 0)
        {
            throw new AudioCaptureException(
                $"A block of {block.Length} bytes is not whole samples of {format}.");
        }

        var read = Samples.ReaderFor(format);
        var peak = 0f;
        for (var offset = 0; offset + width <= block.Length; offset += width)
        {
            var sample = read(block.Slice(offset, width));

            if (float.IsFinite(sample))
            {
                peak = MathF.Max(peak, MathF.Abs(sample));
            }
        }

        return new LevelReading(peak);
    }

    public static LevelReading Peak(ReadOnlySpan<byte> block, StreamFormat format, int channel)
    {
        ArgumentNullException.ThrowIfNull(format);

        if (channel < 0 || channel >= format.Channels)
        {
            throw new AudioCaptureException($"{format} has no channel {channel} to meter.");
        }

        Samples.FramesIn(block.Length, format);

        var read = Samples.ReaderFor(format);
        var width = format.BytesPerSample;
        var frame = width * format.Channels;
        var peak = 0f;
        for (var offset = channel * width; offset + width <= block.Length; offset += frame)
        {
            var sample = read(block.Slice(offset, width));

            if (float.IsFinite(sample))
            {
                peak = MathF.Max(peak, MathF.Abs(sample));
            }
        }

        return new LevelReading(peak);
    }

    public static void EnsureSupported(StreamFormat format) => Peak([], format);
}
