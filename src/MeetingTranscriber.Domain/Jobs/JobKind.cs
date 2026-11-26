namespace MeetingTranscriber.Domain.Jobs;

public enum JobKind
{
    Capture = 1,
    Finalize = 2,
    Transcribe = 3,
    Extract = 4,
    Render = 5,
    Backup = 6,
}
