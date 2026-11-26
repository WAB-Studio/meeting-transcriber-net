using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Jobs;

public class CaptureRun
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public UtcTimestamp StartedAt { get; set; }

    public UtcTimestamp? FinishedAt { get; set; }

    public CaptureMode OthersCaptureMode { get; set; }

    public string? OthersProcess { get; set; }

    public string? MeDeviceId { get; set; }

    public string? MeDeviceName { get; set; }

    public int SampleRate { get; set; }

    public int ChannelCount { get; set; }

    public int BitsPerSample { get; set; }

    public Duration? Drift { get; set; }

    public bool Recovered { get; set; }

    public string? LastError { get; set; }
}

public class CaptureSourceChange
{
    public Guid MeetingId { get; set; }

    public UtcTimestamp At { get; set; }

    public AudioChannel Channel { get; set; }

    public required string Heard { get; set; }

    public required string WasHearing { get; set; }

    public string? DeviceId { get; set; }

    public CaptureMode? Mode { get; set; }
}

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

public sealed class ExtractionRunRefusal
{
    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public ExtractionCondition Condition { get; set; }

    public required string Path { get; set; }

    public string? Statement { get; set; }
}
