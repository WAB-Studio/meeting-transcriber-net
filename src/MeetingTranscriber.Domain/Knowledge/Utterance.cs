using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public class Utterance
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public int Ordinal { get; set; }

    public Duration Start { get; set; }

    public Duration End { get; set; }

    public AudioChannel? Channel { get; set; }

    public required string SpeakerLabel { get; set; }

    public required string Text { get; set; }

    public double? Confidence { get; set; }
}
