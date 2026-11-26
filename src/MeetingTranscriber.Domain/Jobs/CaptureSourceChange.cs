using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Jobs;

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
