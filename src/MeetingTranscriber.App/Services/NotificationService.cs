using System.Collections.ObjectModel;

namespace MeetingTranscriber.App.Services;

// Outcomes of what somebody just did, shown over every screen. What went well goes on its own;
// what went wrong stays until it is closed. The same words twice are shown once.
public sealed class NotificationService : INotificationService
{
    private static readonly TimeSpan Lingers = TimeSpan.FromSeconds(5);

    public ObservableCollection<Notification> Shown { get; } = [];

    public void Notify(NotificationSeverity severity, string text)
    {
        var notification = new Notification(severity, text);

        if (Shown.Contains(notification))
        {
            return;
        }

        Shown.Add(notification);

        if (severity is NotificationSeverity.Informational or NotificationSeverity.Success)
        {
            _ = DismissLaterAsync(notification);
        }
    }

    public void Dismiss(Notification notification) => Shown.Remove(notification);

    private async Task DismissLaterAsync(Notification notification)
    {
        await Task.Delay(Lingers);
        Dismiss(notification);
    }
}
