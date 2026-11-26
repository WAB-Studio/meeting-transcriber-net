using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public sealed record SummaryVersion(Guid RunId, string WrittenBy, UtcTimestamp AcceptedAt, bool IsShown);
