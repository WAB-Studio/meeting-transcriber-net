using CommunityToolkit.Mvvm.ComponentModel;

using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

// A section of Settings over the corpus's preferences: read when Settings opens, saved one change at a
// time, and shown as stored again when a save fails.
public abstract class PreferencesViewModel(AppSession session, ISettingsService settings, INotificationService notifications) : ObservableObject
{
    public bool PreferencesAreLive => Folder is not null && Saved is not null;

    protected AppSession Session { get; } = session;

    protected ISettingsService Settings { get; } = settings;

    protected INotificationService Notifications { get; } = notifications;

    protected DirectoryInfo? Folder => Session.Corpus?.Folder;

    protected CorpusPreferences? Saved { get; set; }

    public virtual void Open()
    {
        try
        {
            Saved = Folder is null ? CorpusPreferences.Default : Settings.Read(Folder);
        }
        catch (Exception unread) when (ScreenFailures.Reportable(unread))
        {
            Saved = null;
            Notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(unread.Message));
        }

        OnPropertyChanged(nameof(PreferencesAreLive));
        Render();
    }

    protected abstract void Render();

    protected async Task SaveAsync(CorpusPreferences wanted, Action<CorpusSettings, UtcTimestamp> write)
    {
        if (Folder is not { } folder)
        {
            return;
        }

        Saved = wanted;

        try
        {
            await Settings.SaveAsync(folder, write);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Open();
            Notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }
    }
}
