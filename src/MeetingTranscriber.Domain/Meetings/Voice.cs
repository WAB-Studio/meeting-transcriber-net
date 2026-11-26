using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Domain.Meetings;

public sealed record Voice(
    string Label,
    bool IsTheMicrophonesOwn,
    int Number,
    int TurnsSaid,
    Turn Quoted,
    SoloClip? Alone,
    IReadOnlyList<SoloClip> OtherStretches,
    Guid? PersonId,
    string? PersonName,
    bool SettledByTheRecording);
