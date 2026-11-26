namespace MeetingTranscriber.Domain.Knowledge;

public sealed record ExtractionRefusal(ExtractionCondition Condition, string Path, string? Statement);
