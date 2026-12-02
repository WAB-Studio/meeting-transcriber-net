using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Timeline;

// How fast one device really runs: frames it produced over QPC ticks elapsed. Two "48 kHz"
// devices are two crystals, and this measured difference is the drift the timeline removes.
internal sealed class SourceClock
{
    // A real audio clock is within 100 ppm of its label; 0.5% off is a counter describing
    // something else, and nothing would line the two streams up.
    private const double Tolerance = 0.005;

    // Packet instants jitter by about a millisecond, so the label is used until 5 s of either
    // clock have passed (either, so a frozen counter cannot keep the window short for ever).
    private const int SettlesSeconds = 5;

    private readonly AudioChannel channel;
    private readonly int nominal;
    private bool started;
    private MonotonicInstant anchor;
    private long anchorPosition;
    private long latestPosition;
    private MonotonicInstant latest;

    internal SourceClock(AudioChannel channel, int nominalRate)
    {
        this.channel = channel;
        nominal = nominalRate;
        Rate = nominalRate;
    }

    internal double Rate { get; private set; }

    internal void Observe(long position, MonotonicInstant at)
    {
        if (!started)
        {
            started = true;
            anchor = at;
            anchorPosition = position;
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

        var frames = latestPosition - anchorPosition;
        var ticks = latest.Since(anchor);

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
