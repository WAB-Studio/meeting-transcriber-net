namespace MeetingTranscriber.Domain.Meetings.Classification;

public sealed class ClassificationException(string message) : InvalidOperationException(message);
