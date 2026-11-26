namespace MeetingTranscriber.Domain.Artifacts;

public sealed record ResponseSeries(Artifact? Highest, int HighestVersion, Artifact? Unplaced)
{
    public int Next => HighestVersion + 1;
}
