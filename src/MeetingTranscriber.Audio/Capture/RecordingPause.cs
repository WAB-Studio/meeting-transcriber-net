using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

public sealed class RecordingPause
{
    private static readonly byte[] Silence = new byte[64 * 1024];

    private volatile bool paused;

    private readonly Lock counting = new();

    private Duration before;
    private UtcTimestamp? since;

    public bool IsPaused => paused;

    public bool Pause(UtcTimestamp at)
    {
        lock (counting)
        {
            if (paused)
            {
                return false;
            }

            since = at;
            paused = true;
            return true;
        }
    }

    public bool Resume(UtcTimestamp at)
    {
        lock (counting)
        {
            if (!paused)
            {
                return false;
            }

            before += Stretch(at);
            since = null;
            paused = false;
            return true;
        }
    }

    public Duration PausedFor(UtcTimestamp now)
    {
        lock (counting)
        {
            return before + Stretch(now);
        }
    }

    private Duration Stretch(UtcTimestamp to) =>
        since is { } from && to > from ? to - from : Duration.Zero;

    public CapturePacket Reaching(CapturePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        return paused ? packet with { Samples = Nothing(packet.Samples.Length) } : packet;
    }

    private static ReadOnlyMemory<byte> Nothing(int bytes) =>
        bytes <= Silence.Length ? Silence.AsMemory(0, bytes) : new byte[bytes];
}
