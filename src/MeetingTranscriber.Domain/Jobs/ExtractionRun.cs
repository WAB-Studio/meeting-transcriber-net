using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Jobs;

public class ExtractionRun
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid JobId { get; set; }

    public required string Provider { get; set; }

    public string? ProviderVersion { get; set; }

    public string? Model { get; set; }

    public required string PromptVersion { get; set; }

    public required string SchemaVersion { get; set; }

    public required string InputHash { get; set; }

    public string? RawOutputHash { get; set; }

    public string? SessionId { get; set; }

    public Guid? CorrectsRunId { get; set; }

    public Guid? OutputArtifactId { get; set; }

    public UtcTimestamp? AcceptedAt { get; set; }

    public UtcTimestamp? ChosenAt { get; set; }

    public UtcTimestamp CreatedAt { get; set; }

    public string? LastError { get; set; }
}
