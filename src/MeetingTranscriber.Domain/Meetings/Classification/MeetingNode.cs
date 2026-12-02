using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Classification;

public class MeetingNode
{
    public Guid MeetingId { get; set; }

    public Guid NodeId { get; set; }

    public MeetingNodeRole Role { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
