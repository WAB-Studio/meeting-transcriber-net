using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public sealed record SoloClip(Duration From, Duration To);
