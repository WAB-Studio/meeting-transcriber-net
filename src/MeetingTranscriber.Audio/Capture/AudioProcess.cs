namespace MeetingTranscriber.Audio.Capture;

public sealed record AudioProcess(int Id, string Name, int StartedBy)
{
    public override string ToString() => $"{Name} (pid {Id})";
}
