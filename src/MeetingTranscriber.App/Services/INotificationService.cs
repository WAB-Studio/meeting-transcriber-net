using System.Collections.ObjectModel;

namespace MeetingTranscriber.App.Services;

public interface INotificationService
{
    ObservableCollection<Notification> Shown { get; }

    void Notify(NotificationSeverity severity, string text);

    void Dismiss(Notification notification);

    void Info(string text) => Notify(NotificationSeverity.Informational, text);

    void Success(string text) => Notify(NotificationSeverity.Success, text);

    void Warning(string text) => Notify(NotificationSeverity.Warning, text);

    void Error(string text) => Notify(NotificationSeverity.Error, text);
}
