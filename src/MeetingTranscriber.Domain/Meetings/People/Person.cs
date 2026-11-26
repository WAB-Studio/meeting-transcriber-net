using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.People;

public class Person
{
    public Guid Id { get; set; }

    public required string DisplayName { get; set; }

    public bool IsMe { get; set; }

    public UtcTimestamp CreatedAt { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}
