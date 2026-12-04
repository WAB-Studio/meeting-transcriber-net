using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Labels;

// A label set by hand. The labels a person spoke under are derived from the meetings and never stored.
public class PersonLabel
{
    public Guid PersonId { get; set; }

    public Guid LabelId { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
