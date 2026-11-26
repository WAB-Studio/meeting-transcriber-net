using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Capture;

// What one source's packets add up to: placed by device position (via SourcePositions, as the
// timeline places them) rather than by bytes, because a dropped stretch is a jump in positions
// and nothing at all in a byte count. Written on the capture thread, read by whoever reports.
public sealed class PacketTally
{
    private const long TicksPerMillisecond = MonotonicInstant.TicksPerSecond / 1000;

    private readonly Lock gate = new();

    private StreamFormat format;
    private SourcePositions positions;

    private MonotonicInstant previous;
    private long first;
    private long next;
    private long packets;
    private long lost;
    private long unvouched;
    private long closest;
    private long furthest;

    private long coveredMs;
    private long lostMs;

    private MonotonicInstant origin;
    private bool anchored;

    private bool started;
    private bool vouched;
    private bool stepped;

    public PacketTally(StreamFormat format)
    {
        this.format = format;
        positions = new SourcePositions(format.SampleRate);
    }

    public long Packets
    {
        get
        {
            lock (gate)
            {
                return packets;
            }
        }
    }

    public Duration Covers
    {
        get
        {
            lock (gate)
            {
                return Duration.FromMilliseconds(coveredMs + Milliseconds(started ? next - first : 0));
            }
        }
    }

    public Duration Lost
    {
        get
        {
            lock (gate)
            {
                return Duration.FromMilliseconds(lostMs + Milliseconds(lost));
            }
        }
    }

    public long Unvouched
    {
        get
        {
            lock (gate)
            {
                return unvouched;
            }
        }
    }

    public Duration Closest
    {
        get
        {
            lock (gate)
            {
                return stepped ? Duration.FromMilliseconds(closest / TicksPerMillisecond) : Duration.Zero;
            }
        }
    }

    public Duration Furthest
    {
        get
        {
            lock (gate)
            {
                return Duration.FromMilliseconds(furthest / TicksPerMillisecond);
            }
        }
    }

    public void Add(CapturePacket packet)
    {
        lock (gate)
        {
            if (packet.Opening is { } opening)
            {
                Changed(opening, packet);
            }

            var frames = Samples.FramesIn(packet.Samples.Length, format);
            packets++;

            var position = positions.For(packet, frames);

            if (started)
            {
                lost += Math.Max(0, position - next);
            }
            else
            {
                started = true;
                first = position;
            }

            next = position + frames;

            if (!packet.TimingIsSound)
            {
                unvouched++;
                return;
            }

            if (!anchored)
            {
                anchored = true;
                origin = packet.CapturedAt;
            }

            if (vouched)
            {
                Step(packet.CapturedAt);
            }

            previous = packet.CapturedAt;
            vouched = true;
        }
    }

    private void Step(MonotonicInstant at)
    {
        var apart = Math.Max(0, at.Since(previous));

        closest = stepped ? Math.Min(closest, apart) : apart;
        furthest = Math.Max(furthest, apart);
        stepped = true;
    }

    private void Changed(StreamFormat opening, CapturePacket packet)
    {
        coveredMs += Milliseconds(started ? next - first : 0);
        lostMs += Milliseconds(lost);

        if (anchored && packet.TimingIsSound)
        {
            var seam = Math.Max(0, (packet.CapturedAt.Since(origin) / TicksPerMillisecond) - coveredMs);
            coveredMs += seam;
            lostMs += seam;
        }

        format = opening;
        positions = new SourcePositions(opening.SampleRate);
        started = false;
        vouched = false;
        first = 0;
        next = 0;
        lost = 0;
    }

    private long Milliseconds(long frames) => frames * 1000 / format.SampleRate;
}
