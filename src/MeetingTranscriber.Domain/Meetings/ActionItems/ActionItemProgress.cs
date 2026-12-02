using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.ActionItems;

public class ActionItemProgress : IExtractionPosition
{
    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public ActionItemState State { get; set; } = ActionItemState.Open;

    public Guid? OwnerPersonId { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}
