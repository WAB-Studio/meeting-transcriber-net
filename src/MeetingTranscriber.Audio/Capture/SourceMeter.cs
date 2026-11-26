namespace MeetingTranscriber.Audio.Capture;

public sealed class SourceMeter
{
    private readonly Lock gate = new();
    private float recent;
    private float loudest;

    public LevelReading Loudest
    {
        get
        {
            lock (gate)
            {
                return new LevelReading(loudest);
            }
        }
    }

    public void Add(LevelReading block)
    {
        lock (gate)
        {
            recent = MathF.Max(recent, block.Peak);
            loudest = MathF.Max(loudest, block.Peak);
        }
    }

    public LevelReading Read()
    {
        lock (gate)
        {
            var reading = new LevelReading(recent);
            recent = 0;
            return reading;
        }
    }
}
