namespace MeetingTranscriber.Audio.Timeline;

// A growable FIFO of mono samples between a source's resampler and the timeline's writes.
internal sealed class SampleBuffer
{
    private short[] items = new short[4096];
    private int start;

    internal int Count { get; private set; }

    internal void Add(ReadOnlySpan<short> samples)
    {
        if (start + Count + samples.Length > items.Length)
        {
            var room = Count + samples.Length <= items.Length
                ? items
                : new short[Math.Max(items.Length * 2, Count + samples.Length)];
            items.AsSpan(start, Count).CopyTo(room);
            items = room;
            start = 0;
        }

        samples.CopyTo(items.AsSpan(start + Count));
        Count += samples.Length;
    }

    internal void Take(Span<short> into)
    {
        items.AsSpan(start, into.Length).CopyTo(into);
        start += into.Length;
        Count -= into.Length;

        if (Count == 0)
        {
            start = 0;
        }
    }
}
