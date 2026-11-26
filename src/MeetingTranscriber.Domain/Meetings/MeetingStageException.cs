namespace MeetingTranscriber.Domain.Meetings;

public sealed class MeetingStageException(string message) : InvalidOperationException(message);
