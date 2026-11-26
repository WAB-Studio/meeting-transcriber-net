namespace MeetingTranscriber.Audio;

public sealed class Handover
{
    private readonly Lock gate = new();

    private readonly Action<Exception?> report;

    private Exception? failure;
    private bool ended;
    private bool tookOver;
    private bool retired;

    public Handover(Action<Exception?> report)
    {
        ArgumentNullException.ThrowIfNull(report);

        this.report = report;
    }

    public void Ended(Exception? stopped)
    {
        bool now;
        lock (gate)
        {
            if (ended || retired)
            {
                return;
            }

            ended = true;
            failure = stopped;
            now = tookOver;
        }

        if (now)
        {
            report(stopped);
        }
    }

    public void TookOver()
    {
        bool now;
        Exception? why;
        lock (gate)
        {
            if (tookOver)
            {
                return;
            }

            tookOver = true;
            now = ended;
            why = failure;
        }

        if (now)
        {
            report(why);
        }
    }

    public void Retire()
    {
        lock (gate)
        {
            retired = true;
        }
    }
}
