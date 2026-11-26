namespace MeetingTranscriber.Domain.Meetings.Progress;

public sealed class MeetingStageException(string message) : InvalidOperationException(message);
