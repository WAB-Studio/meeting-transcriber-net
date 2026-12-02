using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public sealed record Insight(
    InsightKind Kind,
    string Says,
    Duration At,
    int TurnOrdinal,
    string Quoted,
    string SpeakerLabel);
