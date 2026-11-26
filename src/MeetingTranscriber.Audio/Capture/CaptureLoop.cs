namespace MeetingTranscriber.Audio.Capture;

// The thread one device's capture runs on. Every wait on it is bounded by StopsWithin, because a
// driver wedged inside WASAPI or a USB microphone pulled out mid call can sit in a call for ever,
// and an unbounded join would hang the application on it. A loop that misses the deadline is
// abandoned: never waited on again, and nothing it still uses is disposed underneath it.
public sealed class CaptureLoop : IDisposable
{
    public static readonly TimeSpan StopsWithin = TimeSpan.FromSeconds(5);

    private readonly object gate = new();

    private readonly Thread thread;
    private volatile bool running = true;
    private volatile bool underway;
    private volatile bool abandoned;

    private CaptureLoop(string name, Action<CaptureLoop> body) =>
        thread = new Thread(() => body(this)) { IsBackground = true, Name = name };

    public bool Running => running;

    public bool Abandoned => abandoned;

    // Returns once the body says it is underway, or at the deadline with the loop abandoned.
    public static CaptureLoop Start(string name, Action<CaptureLoop> drain)
    {
        var loop = new CaptureLoop(name, drain);
        loop.thread.Start();

        lock (loop.gate)
        {
            if (!loop.underway)
            {
                Monitor.Wait(loop.gate, StopsWithin);
            }

            loop.abandoned = !loop.underway;
        }

        return loop;
    }

    public void AskToStop() => running = false;

    public void Underway()
    {
        underway = true;

        lock (gate)
        {
            Monitor.PulseAll(gate);
        }
    }

    // An abandoned loop is not given a second deadline: one wedged device must not turn a
    // shutdown into minutes.
    public void Dispose()
    {
        running = false;
        abandoned = !thread.Join(abandoned ? TimeSpan.Zero : StopsWithin);
    }
}
