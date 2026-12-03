using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Labels;

public class MeetingLabel
{
    public Guid MeetingId { get; set; }

    public Guid LabelId { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
