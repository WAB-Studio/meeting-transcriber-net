using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public class TurnSource
{
    public Guid MeetingId { get; set; }

    public Guid ResponseArtifactId { get; set; }

    public UtcTimestamp ProjectedAt { get; set; }
}
