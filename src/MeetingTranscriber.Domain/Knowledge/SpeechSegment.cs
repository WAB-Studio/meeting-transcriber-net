using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public readonly record struct SpeechSegment(
    Duration Start,
    Duration End,
    AudioChannel? Channel,
    string SpeakerLabel,
    string Text,
    double? Confidence = null);
