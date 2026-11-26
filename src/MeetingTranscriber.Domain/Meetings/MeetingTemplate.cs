using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public class MeetingTemplate
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
