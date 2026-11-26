namespace MeetingTranscriber.Domain.Meetings;

public sealed class ClassificationException(string message) : InvalidOperationException(message);
