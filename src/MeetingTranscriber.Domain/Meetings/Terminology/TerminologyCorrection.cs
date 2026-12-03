using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Terminology;

public class TerminologyCorrection
{
    public Guid Id { get; set; }

    public Guid? LabelId { get; set; }

    public Guid? MeetingId { get; set; }

    public required string WrongText { get; set; }

    public required string CorrectText { get; set; }

    public TerminologyMatchMode MatchMode { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
