using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public class Meeting
{
    public Guid Id { get; set; }

    public string? Title { get; set; }

    public string? Context { get; set; }

    public UtcTimestamp StartedAt { get; set; }

    public Duration? Duration { get; set; }

    public SourceProfile SourceProfile { get; set; }

    public required string Language { get; set; }

    public LifecycleState LifecycleState { get; set; } = LifecycleState.Active;

    public UtcTimestamp CreatedAt { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }

    public UtcTimestamp? DeletedAt { get; set; }

    public UtcTimestamp? ArchivedAt { get; set; }

    public UtcTimestamp? AudioRemovedAt { get; set; }
}
