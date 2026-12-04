using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Labels;

public class MeetingTypeLink
{
    public Guid MeetingId { get; set; }

    public Guid MeetingTypeId { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
