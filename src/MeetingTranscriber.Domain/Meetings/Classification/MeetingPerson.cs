using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Classification;

public class MeetingPerson
{
    public Guid MeetingId { get; set; }

    public Guid PersonId { get; set; }

    public MeetingPersonRole Role { get; set; } = MeetingPersonRole.Attended;

    public UtcTimestamp CreatedAt { get; set; }
}
