using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Voices;

public sealed record SoloClip(Duration From, Duration To);
