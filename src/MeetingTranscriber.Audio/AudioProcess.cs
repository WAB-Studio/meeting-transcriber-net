namespace MeetingTranscriber.Audio;

public sealed record AudioProcess(int Id, string Name, int StartedBy)
{
    public override string ToString() => $"{Name} (pid {Id})";
}
