using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class NodexSettingsViewModel(
    AppSession session, INodexService nodex, INotificationService notifications, IDialogService dialogs) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepCommand))]
    public partial string Url { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepCommand))]
    public partial string Key { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? AccountState { get; private set; }

    [ObservableProperty]
    public partial bool AccountMayBeRemoved { get; private set; }

    [ObservableProperty]
    public partial string? SyncState { get; private set; }

    [ObservableProperty]
    public partial string? LastError { get; private set; }

    public void Open()
    {
        Key = string.Empty;
        Url = Kept()?.Url.ToString() ?? string.Empty;
        _ = ShowAsync();
    }

    public void Close() => Key = string.Empty;

    [RelayCommand(CanExecute = nameof(CanKeep))]
    private async Task KeepAsync()
    {
        var first = Kept() is null;
        try
        {
            nodex.Keep(new NodexAccount(new Uri(Url.Trim()), Key.Trim()));
            notifications.Success("Settings_NodexKept".GetLocalized());
        }
        catch (Win32Exception)
        {
            notifications.Error("Settings_ThisMachineWouldNotKeepTheKey".GetLocalized());
            first = false;
        }
        finally
        {
            Key = string.Empty;
        }

        if (first && await dialogs.ConfirmAsync(
            "Settings_NodexPastTitle".GetLocalized(),
            "Settings_NodexPastSays".GetLocalized(),
            "Settings_NodexSyncPast".GetLocalized(),
            "Settings_NodexNotNow".GetLocalized()))
        {
            await SyncPastAsync();
            return;
        }

        await ShowAsync();
    }

    [RelayCommand]
    private async Task SyncPastAsync()
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            var queued = await Task.Run(() => nodex.QueueEverySummarised(folder));
            notifications.Success("Settings_NodexPastQueued".GetLocalized(queued));
        }
        catch (Exception unwritten) when (ScreenFailures.Reportable(unwritten))
        {
            notifications.Error("Settings_NodexPastNotQueued".GetLocalized());
        }

        await ShowAsync();
    }

    private bool CanKeep() =>
        Key.Trim().Length > 0
        && Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps;

    [RelayCommand]
    private void Remove()
    {
        try
        {
            nodex.Forget();
        }
        catch (Win32Exception)
        {
            notifications.Error("Settings_NodexWasNotRemoved".GetLocalized());
        }

        Url = string.Empty;
        _ = ShowAsync();
    }

    private NodexAccount? Kept()
    {
        try
        {
            return nodex.Account();
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private async Task ShowAsync()
    {
        var account = Kept();
        AccountState = account is null
            ? "Settings_NodexIsNotSetUp".GetLocalized()
            : "Settings_NodexIsSetUp".GetLocalized(account.Url.Host);
        AccountMayBeRemoved = account is not null;

        try
        {
            var standing = session.Corpus?.Folder is { } folder ? await Task.Run(() => nodex.Standing(folder)) : null;
            SyncState = standing is null
                ? null
                : DisplayFormatter.Beside(
                    standing.LastSynced is { } at ? "Settings_NodexLastSynced".GetLocalized(DisplayFormatter.At(at)) : "Settings_NodexNeverSynced".GetLocalized(),
                    "Settings_NodexPending".GetLocalized(standing.Pending));
            LastError = standing?.LastError is { } error ? "Settings_NodexLastError".GetLocalized(error) : null;
        }
        catch (Exception unread) when (ScreenFailures.Reportable(unread))
        {
            SyncState = "Settings_NodexStateUnread".GetLocalized();
            LastError = null;
        }
    }
}
