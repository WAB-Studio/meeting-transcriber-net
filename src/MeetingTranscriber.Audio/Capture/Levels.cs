namespace MeetingTranscriber.Audio.Capture;

public static class Levels
{
    // The loudest sample of every channel a block interleaves.
    public static LevelReading Peak(ReadOnlySpan<byte> block, StreamFormat format) =>
        Peak(block, format, 0, format.BytesPerSample);

    public static LevelReading Peak(ReadOnlySpan<byte> block, StreamFormat format, int channel) =>
        Peak(block, format, channel * format.BytesPerSample, format.BytesPerSample * format.Channels);

    // Throws for a format the samples cannot be read in, before anything is opened on it.
    public static void EnsureSupported(StreamFormat format) => Samples.ReaderFor(format);

    private static LevelReading Peak(ReadOnlySpan<byte> block, StreamFormat format, int first, int step)
    {
        var read = Samples.ReaderFor(format);
        var width = format.BytesPerSample;
        var peak = 0f;
        for (var offset = first; offset + width <= block.Length; offset += step)
        {
            // A NaN would stick a meter for the rest of the meeting.
            var sample = read(block.Slice(offset, width));
            if (float.IsFinite(sample))
            {
                peak = MathF.Max(peak, MathF.Abs(sample));
            }
        }

        return new LevelReading(peak);
    }
}
