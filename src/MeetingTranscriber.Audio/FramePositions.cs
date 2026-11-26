namespace MeetingTranscriber.Audio;

public sealed class FramePositions
{
    private readonly Lock ordering = new();

    private readonly int sampleRate;
    private MonotonicInstant anchor;
    private long anchoredAt;
    private long next;
    private bool anchored;

    public FramePositions(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        this.sampleRate = sampleRate;
    }

    public long For(MonotonicInstant at, bool timingIsSound, int frames)
    {
        lock (ordering)
        {
            var where = Where(at, timingIsSound);
            next = where + frames;
            return where;
        }
    }

    private long Where(MonotonicInstant at, bool timingIsSound)
    {
        if (!timingIsSound)
        {
            return next;
        }

        if (!anchored)
        {
            anchored = true;
            anchor = at;

            anchoredAt = next;
            return next;
        }

        return Math.Max(next, anchoredAt + (at.Since(anchor) * sampleRate / MonotonicInstant.TicksPerSecond));
    }
}
