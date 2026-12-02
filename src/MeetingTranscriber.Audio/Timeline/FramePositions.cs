namespace MeetingTranscriber.Audio.Timeline;

// Places packets by the clock alone, for a loopback (whose device position counts nothing useful)
// and for a source whose counter was given up. Shared across a channel's device handovers, so
// the new stream carries on from where the old one ended; the lock covers that overlap.
public sealed class FramePositions(int sampleRate)
{
    private readonly Lock ordering = new();

    private MonotonicInstant anchor;
    private long anchoredAt;
    private long next;
    private bool anchored;

    public long For(MonotonicInstant at, bool timingIsSound, int frames)
    {
        lock (ordering)
        {
            var where = Where(at, timingIsSound);
            next = where + frames;
            return where;
        }
    }

    // Never behind where the last packet ended, and an unvouched instant is not measured at all.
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
