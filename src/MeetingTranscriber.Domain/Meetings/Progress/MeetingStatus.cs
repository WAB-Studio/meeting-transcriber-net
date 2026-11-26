namespace MeetingTranscriber.Domain.Meetings.Progress;

public enum MeetingStatus
{
    NoAudio = 1,

    Recorded = 2,

    Queued = 3,

    Transcribing = 4,

    Transcribed = 5,

    Summarising = 6,

    Summarised = 7,

    Ignored = 8,

    Stopped = 9,
}
