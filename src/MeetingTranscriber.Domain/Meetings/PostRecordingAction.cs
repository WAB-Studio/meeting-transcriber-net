namespace MeetingTranscriber.Domain.Meetings;

public enum PostRecordingAction
{
    DoNothing = 1,

    Transcribe = 2,

    TranscribeAndSummarise = 3,
}
