namespace MeetingTranscriber.Audio.Capture;

// While a channel moves, the stream being replaced may end before or after the new one takes
// over. Its end is reported only once the move went through, and never once a later move retired it.
public sealed class Handover(Action<Exception?> report)
{
    private readonly Lock gate = new();

    private Exception? failure;
    private bool ended;
    private bool tookOver;
    private bool retired;

    public void Ended(Exception? stopped)
    {
        lock (gate)
        {
            if (ended || retired)
            {
                return;
            }

            ended = true;
            failure = stopped;
            if (!tookOver)
            {
                return;
            }
        }

        report(stopped);
    }

    public void TookOver()
    {
        lock (gate)
        {
            if (tookOver)
            {
                return;
            }

            tookOver = true;
            if (!ended)
            {
                return;
            }
        }

        report(failure);
    }

    public void Retire()
    {
        lock (gate)
        {
            retired = true;
        }
    }
}
