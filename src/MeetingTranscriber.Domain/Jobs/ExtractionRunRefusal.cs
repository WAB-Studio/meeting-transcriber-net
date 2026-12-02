using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Domain.Jobs;

public sealed class ExtractionRunRefusal
{
    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public ExtractionCondition Condition { get; set; }

    public required string Path { get; set; }

    public string? Statement { get; set; }
}
