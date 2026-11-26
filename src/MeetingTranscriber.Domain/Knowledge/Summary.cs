using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public class Summary
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid ExtractionRunId { get; set; }

    public string? Abstract { get; set; }

    public string? Body { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
