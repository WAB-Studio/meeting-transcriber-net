using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Labels;

public class Label
{
    // Three levels: a root is at depth 0.
    public const int MaxDepth = 2;

    public Guid Id { get; set; }

    public Guid? ParentId { get; set; }

    public required string Name { get; set; }

    public UtcTimestamp CreatedAt { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}
