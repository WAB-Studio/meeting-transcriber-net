using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio;

internal sealed class SourceClock
{
    private const double Tolerance = 0.005;

    private const int SettlesSeconds = 5;

    private readonly AudioChannel channel;
    private readonly int nominal;
    private long latestPosition;
    private MonotonicInstant latest;

    internal SourceClock(AudioChannel channel, int nominalRate)
    {
        if (nominalRate <= 0)
        {
            throw new AudioCaptureException($"A device cannot run at {nominalRate} Hz.");
        }

        this.channel = channel;
        nominal = nominalRate;
        Rate = nominalRate;
    }

    internal bool Started { get; private set; }

    internal MonotonicInstant Anchor { get; private set; }

    internal long AnchorPosition { get; private set; }

    internal double Rate { get; private set; }

    internal void Observe(long position, MonotonicInstant at)
    {
        if (!Started)
        {
            Started = true;
            Anchor = at;
            AnchorPosition = position;
            latestPosition = position;
            latest = at;
            return;
        }

        if (at < latest)
        {
            throw new AudioCaptureException(
                $"The {channel} source read frame {position} {latest.Since(at) / 10_000d:0.###} ms "
                + "before the packet in front of it, and a monotonic clock does not go back.");
        }

        latestPosition = position;
        latest = at;
        Measure();
    }

    private void Measure()
    {
        var frames = latestPosition - AnchorPosition;
        var ticks = latest.Since(Anchor);

        if (ticks < SettlesSeconds * MonotonicInstant.TicksPerSecond
            && frames < (long)SettlesSeconds * nominal)
        {
            return;
        }

        var measured = ticks > 0
            ? frames * (double)MonotonicInstant.TicksPerSecond / ticks
            : double.PositiveInfinity;

        if (Math.Abs(measured - nominal) > nominal * Tolerance)
        {
            throw new AudioCaptureException(
                $"The {channel} source produced {frames} frames in "
                + $"{ticks / (double)MonotonicInstant.TicksPerSecond:0.###} s, which is "
                + $"{measured:0} Hz for a device that says it runs at {nominal} Hz. "
                + "One of the two counters is not describing this device, and the two sources "
                + "cannot be lined up against it.");
        }

        Rate = measured;
    }
}
