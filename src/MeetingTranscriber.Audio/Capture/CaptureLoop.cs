namespace MeetingTranscriber.Audio.Capture;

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

    public bool Abandoned
    {
        get => abandoned;
        private set => abandoned = value;
    }

    public static CaptureLoop Start(string name, Action<CaptureLoop> drain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(drain);

        var loop = new CaptureLoop(name, drain);
        loop.thread.Start();
        loop.WaitToGetUnderway();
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

    public void Dispose()
    {
        running = false;

        Abandoned = !thread.Join(Abandoned ? TimeSpan.Zero : StopsWithin);
    }

    private void WaitToGetUnderway()
    {
        lock (gate)
        {
            if (!underway)
            {
                Monitor.Wait(gate, StopsWithin);
            }

            Abandoned = !underway;
        }
    }
}
