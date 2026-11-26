using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public class Setting
{
    public required string Key { get; set; }

    public required string Value { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}

public class AuditEvent
{
    public long Id { get; set; }

    public UtcTimestamp OccurredAt { get; set; }

    public AuditActor Actor { get; set; }

    public required string Action { get; set; }

    public Guid? MeetingId { get; set; }

    public string? Detail { get; set; }
}
