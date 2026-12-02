using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public sealed record InsightAuthors(
    string? Transcriber,
    UtcTimestamp? TranscribedAt,
    string? Summariser,
    UtcTimestamp? SummarisedAt)
{
    public static InsightAuthors None { get; } = new(null, null, null, null);
}
