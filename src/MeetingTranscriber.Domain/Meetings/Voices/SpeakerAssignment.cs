using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Voices;

public class SpeakerAssignment
{
    public Guid MeetingId { get; set; }

    public required string SpeakerLabel { get; set; }

    public Guid PersonId { get; set; }

    public SpeakerAssignmentSource AssignedBy { get; set; }

    public UtcTimestamp AssignedAt { get; set; }
}
