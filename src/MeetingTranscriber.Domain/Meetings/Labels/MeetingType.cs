using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Labels;

// What kind of meeting it was (Demo, Daily…): one flat list, the same in every project. Names are
// unique regardless of case.
public class MeetingType
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public UtcTimestamp CreatedAt { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}
