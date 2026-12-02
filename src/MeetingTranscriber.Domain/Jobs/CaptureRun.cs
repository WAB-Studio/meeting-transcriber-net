using MeetingTranscriber.Domain.Audio;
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
