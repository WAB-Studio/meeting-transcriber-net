using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed record NodexRow(string When, string Title, string State, bool IsWaiting, bool IsFailed, string? Error)
{
    public bool IsSynced => !IsWaiting && !IsFailed;
}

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

    // The sync works in the background, so what it has done is read again while Settings is open.
    private static readonly TimeSpan HowOftenTheSyncIsRead = TimeSpan.FromSeconds(3);

    private CancellationTokenSource? _watching;

    [ObservableProperty]
    public partial string SyncState { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<NodexRow> Rows { get; private set; } = [];

    public void Open()
    {
        Key = string.Empty;
        Url = Kept()?.Url.ToString() ?? string.Empty;
        ShowAccount();
        _watching?.Cancel();
        _watching = new CancellationTokenSource();
        _ = WatchAsync(_watching.Token);
    }

    public void Close()
    {
        Key = string.Empty;
        _watching?.Cancel();
        _watching = null;
    }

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
        }

        ShowAccount();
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

        await ShowSyncAsync();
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
        ShowAccount();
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

    private void ShowAccount()
    {
        var account = Kept();
        AccountState = account is null
            ? "Settings_NodexIsNotSetUp".GetLocalized()
            : "Settings_NodexIsSetUp".GetLocalized(account.Url.Host);
        AccountMayBeRemoved = account is not null;
    }

    private async Task WatchAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(HowOftenTheSyncIsRead);
        do
        {
            await ShowSyncAsync();
        }
        while (await timer.WaitForNextTickAsync(CancellationToken.None) && !stopping.IsCancellationRequested);
    }

    private async Task ShowSyncAsync()
    {
        NodexEntry[]? entries;
        try
        {
            entries = session.Corpus?.Folder is { } folder ? await Task.Run(() => nodex.Entries(folder)) : null;
        }
        catch (Exception unread) when (ScreenFailures.Reportable(unread))
        {
            SyncState = "Settings_NodexStateUnread".GetLocalized();
            Rows = [];
            return;
        }

        entries ??= [];
        var waiting = entries.Count(entry => entry.PendingSince is not null && entry.LastError is null);
        var failed = entries.Count(entry => entry.PendingSince is not null && entry.LastError is not null);
        SyncState = entries.Length == 0
            ? "Settings_NodexNothingYet".GetLocalized()
            : waiting + failed == 0
                ? "Settings_NodexAllSynced".GetLocalized(entries.Length)
                : DisplayFormatter.Beside([.. new[]
                {
                    waiting > 0 ? "Settings_NodexWaiting".GetLocalized(waiting) : null,
                    failed > 0 ? "Settings_NodexFailed".GetLocalized(failed) : null,
                }.OfType<string>()]);

        // What still owes Nodex a write first, oldest first; then what went out, latest first.
        NodexRow[] rows = [.. entries
            .OrderBy(entry => entry.PendingSince is null)
            .ThenBy(entry => entry.PendingSince?.Value)
            .ThenByDescending(entry => entry.SyncedAt?.Value)
            .Select(Row)];
        if (!rows.SequenceEqual(Rows))
        {
            Rows = rows;
        }
    }

    private static NodexRow Row(NodexEntry entry)
    {
        var title = string.IsNullOrWhiteSpace(entry.Title) ? "Common_AMeetingNobodyHasNamed".GetLocalized() : entry.Title;
        var when = DisplayFormatter.At(entry.StartedAt);
        return entry switch
        {
            { PendingSince: null, SyncedAt: { } synced } =>
                new(when, title, "Settings_NodexRowSynced".GetLocalized(DisplayFormatter.At(synced)), false, false, null),
            { PendingSince: not null, LastError: { } error } =>
                new(when, title, entry.NextTryAt is { } next ? "Settings_NodexRowRetrying".GetLocalized(DisplayFormatter.TimeOfDay(next)) : "Settings_NodexRowFailed".GetLocalized(), false, true, error),
            _ => new(when, title, "Settings_NodexRowWaiting".GetLocalized(), true, false, null),
        };
    }
}
