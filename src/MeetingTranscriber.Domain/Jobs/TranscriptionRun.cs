using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Jobs;

public class TranscriptionRun
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid JobId { get; set; }

    public required string Provider { get; set; }

    public string? Model { get; set; }

    public SourceProfile SourceProfile { get; set; }

    public required string Language { get; set; }

    public required string AudioSha256 { get; set; }

    public required string BillableConfigHash { get; set; }

    public long? EstimatedCostMicros { get; set; }

    public string? Currency { get; set; }

    public string? PriceTableVersion { get; set; }

    public UtcTimestamp? ApprovedAt { get; set; }

    public Guid? ResponseArtifactId { get; set; }

    public UtcTimestamp CreatedAt { get; set; }

    public UtcTimestamp? FinishedAt { get; set; }

    public string? LastError { get; set; }
}
