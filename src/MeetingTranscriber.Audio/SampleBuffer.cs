namespace MeetingTranscriber.Audio;

internal sealed class SampleBuffer
{
    private short[] items = new short[4096];
    private int start;

    internal int Count { get; private set; }

    internal void Add(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
        {
            return;
        }

        Compact(samples.Length);
        samples.CopyTo(items.AsSpan(start + Count));
        Count += samples.Length;
    }

    internal void Take(Span<short> into)
    {
        if (into.Length > Count)
        {
            throw new AudioCaptureException(
                $"{into.Length} samples were asked of a buffer holding {Count}.");
        }

        items.AsSpan(start, into.Length).CopyTo(into);
        start += into.Length;
        Count -= into.Length;

        if (Count == 0)
        {
            start = 0;
        }
    }

    private void Compact(int room)
    {
        if (start + Count + room <= items.Length)
        {
            return;
        }

        if (Count + room <= items.Length)
        {
            items.AsSpan(start, Count).CopyTo(items);
            start = 0;
            return;
        }

        var grown = new short[Math.Max(items.Length * 2, Count + room)];
        items.AsSpan(start, Count).CopyTo(grown);
        items = grown;
        start = 0;
    }
}
