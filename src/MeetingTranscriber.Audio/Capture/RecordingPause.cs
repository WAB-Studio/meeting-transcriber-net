using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Capture;

// While paused the devices keep running and the spools keep receiving blocks with their real
// positions and instants, zeroed: the timeline stays continuous and pauses.jsonl says what to cut.
public sealed class RecordingPause
{
    private static readonly byte[] Silence = new byte[64 * 1024];

    private readonly Lock counting = new();

    private volatile bool paused;
    private Duration before;
    private UtcTimestamp? since;

    public bool IsPaused => paused;

    public void Pause(UtcTimestamp at)
    {
        lock (counting)
        {
            since = at;
            paused = true;
        }
    }

    public void Resume(UtcTimestamp at)
    {
        lock (counting)
        {
            before += Stretch(at);
            since = null;
            paused = false;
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
        if (!paused)
        {
            return packet;
        }

        var bytes = packet.Samples.Length;
        return packet with { Samples = bytes <= Silence.Length ? Silence.AsMemory(0, bytes) : new byte[bytes] };
    }
}
