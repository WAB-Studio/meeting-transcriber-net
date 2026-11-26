namespace MeetingTranscriber.Domain.Meetings;

public enum AfterARecording
{
    DoNothing = 1,

    Transcribe = 2,

    TranscribeAndSummarise = 3,
}
