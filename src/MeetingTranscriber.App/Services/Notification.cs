namespace MeetingTranscriber.App.Services;

// In InfoBarSeverity's order: the host casts one to the other.
public enum NotificationSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

public sealed record Notification(NotificationSeverity Severity, string Text);
