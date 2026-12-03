namespace MeetingTranscriber.Domain.Meetings.Labels;

public sealed class LabelException(string message) : InvalidOperationException(message);
