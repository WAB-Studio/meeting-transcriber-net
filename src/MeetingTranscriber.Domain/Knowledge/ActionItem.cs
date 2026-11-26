using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public class ActionItem : IExtractionPosition
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public required string Statement { get; set; }

    public DateOnly? DueDate { get; set; }

    public required Citation Evidence { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
