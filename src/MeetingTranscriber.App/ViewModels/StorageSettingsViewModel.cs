using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Export;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class StorageSettingsViewModel(
    AppSession session,
    ISettingsService settings,
    IPickerService pickers,
    IJobRunnerService jobRunner,
    IMessenger messenger,
    INotificationService notifications,
    CommandGuard guard) : PreferencesViewModel(session, settings, notifications)
{
    private bool _corpusIsHeld;
    private DirectoryInfo? _moveTo;

    public bool IsIdle => !IsMoving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsMoving { get; private set; }

    [ObservableProperty]
    public partial string? CorpusPath { get; private set; }

    [ObservableProperty]
    public partial string MoveText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool RemoveTheOldCopy { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool ExportAudio { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool ExportTranscripts { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool ExportSummaries { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool ExportHandCorrections { get; set; } = true;

    [ObservableProperty]
    public partial string LastExport { get; private set; } = string.Empty;

    public override void Open()
    {
        _corpusIsHeld = Folder is { } folder && Session.Corpus?.Refusal is null && Settings.HoldsACorpus(folder);
        base.Open();
        ExportCommand.NotifyCanExecuteChanged();
    }

    protected override void Render()
    {
        var corpus = Session.Corpus;
        CorpusPath = corpus?.Refusal is { } refusal ? Refused(refusal).GetLocalized(corpus.Path) : corpus?.Path;
        MoveText = _moveTo is null ? string.Empty : "Settings_TheMeetingsMoveTo".GetLocalized(_moveTo.FullName);

        LastExport = Saved?.LastExport is { } last
            ? "Settings_LastExport".GetLocalized(
                DisplayFormatter.Beside([
                    DisplayFormatter.At(last.At),
                    last.Meetings == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(last.Meetings),
                    .. last.Kinds.Select(Named)]),
                last.Folder)
            : string.Empty;
    }

    // A folder that holds a corpus is switched to; an empty one, over a corpus that opened, is offered a move.
    [RelayCommand]
    private Task ChangeFolderAsync() => guard.RunAsync(async () =>
    {
        if (await PickFolderAsync() is not { } folder)
        {
            return;
        }

        var inspected = Settings.Inspect(folder);

        if (inspected.Refusal is { } refusal)
        {
            if (refusal == CorpusRefusal.NoCorpus && MayMoveInto(folder))
            {
                _moveTo = folder;
                RemoveTheOldCopy = false;
                Render();
            }
            else
            {
                Notifications.Error(Refused(refusal).GetLocalized(inspected.Path));
            }

            return;
        }

        try
        {
            await Settings.ChooseCorpusAsync(folder);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
            return;
        }

        messenger.Send(new CorpusChanged());
    });

    // Only into a folder that holds nothing at all, so a move cannot mix a corpus into somebody's files.
    private bool MayMoveInto(DirectoryInfo folder)
    {
        if (Folder is not { } current || !Settings.HoldsACorpus(current))
        {
            return false;
        }

        try
        {
            return !Directory.EnumerateFileSystemEntries(folder.FullName).Any();
        }
        catch (Exception unanswered) when (unanswered is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [RelayCommand]
    public void CancelMove()
    {
        _moveTo = null;
        MoveText = string.Empty;
    }

    // Moving the corpus: not under a recording, and with the job runner stopped so nothing writes the
    // folder being left. The setting points at the copy only once it is proven whole; on any failure the
    // old corpus stays in use and the runner starts again over it.
    [RelayCommand]
    private Task MoveAsync() => guard.RunAsync(async () =>
    {
        if (_moveTo is not { } to || Folder is not { } from)
        {
            return;
        }

        if (Session.IsRecording)
        {
            Notifications.Error("Settings_AMeetingIsBeingRecorded".GetLocalized());
            return;
        }

        IsMoving = true;
        var moved = false;

        // Whatever fails, unexpected included, the screen is usable again and the runner restarts over the old corpus.
        try
        {
            await jobRunner.PauseAsync();
            await Settings.MoveCorpusAsync(from, to);
            moved = true;
        }
        catch (Exception failed) when (failed is CorpusMoveException || ScreenFailures.Reportable(failed))
        {
            Notifications.Error(failed is CorpusMoveException refused
                ? Refused(refused.Refusal)
                : "Settings_TheMeetingsCouldNotBeMoved".GetLocalized(failed.Message));
        }
        finally
        {
            IsMoving = false;

            if (!moved)
            {
                jobRunner.Restart();
            }
        }

        if (!moved)
        {
            return;
        }

        CancelMove();
        messenger.Send(new CorpusChanged(RemoveTheOldCopy ? (from, to) : null));
    });

    [RelayCommand(CanExecute = nameof(CanExport))]
    private Task ExportAsync() => guard.RunAsync(async () =>
    {
        if (Folder is not { } folder || await PickFolderAsync() is not { } into)
        {
            return;
        }

        var kinds = Ticked();
        var at = Settings.Now();
        CorpusExportResult exported;

        try
        {
            exported = await Settings.ExportAsync(folder, into.FullName, kinds, at);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
            return;
        }

        Saved = (Saved ?? CorpusPreferences.Default) with
        {
            LastExport = new LastExport(at, [.. kinds.Order()], exported.Meetings, exported.Folder.FullName),
        };
        Render();

        var index = Path.Combine(exported.Folder.FullName, CorpusExport.IndexName);
        if (exported.LeftOut.Count == 1)
        {
            Notifications.Warning("Settings_OneFileWasNotThere".GetLocalized(index));
        }
        else if (exported.LeftOut.Count > 1)
        {
            Notifications.Warning("Settings_SomeFilesWereNotThere".GetLocalized(exported.LeftOut.Count, index));
        }
    });

    private bool CanExport() => _corpusIsHeld && Ticked().Count > 0;

    private HashSet<ExportKind> Ticked()
    {
        var ticked = new HashSet<ExportKind>();
        if (ExportAudio)
        {
            ticked.Add(ExportKind.Audio);
        }

        if (ExportTranscripts)
        {
            ticked.Add(ExportKind.Transcripts);
        }

        if (ExportSummaries)
        {
            ticked.Add(ExportKind.Summaries);
        }

        if (ExportHandCorrections)
        {
            ticked.Add(ExportKind.HandCorrections);
        }

        return ticked;
    }

    private async Task<DirectoryInfo?> PickFolderAsync()
    {
        try
        {
            return await pickers.PickFolderAsync();
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Notifications.Error("Settings_TheFolderPickerDidNotOpen".GetLocalized());
            return null;
        }
    }

    private static string Refused(CorpusRefusal refusal) => refusal switch
    {
        CorpusRefusal.InvalidSetting => "Settings_TheSettingSaysNothingUsable",
        CorpusRefusal.FolderUnreachable => "Settings_TheCorpusFolderDidNotAnswer",
        CorpusRefusal.NoCorpus => "Settings_ThereIsNoCorpusInThatFolder",
        _ => "Settings_TheCorpusFolderGoesWhenThePackageDoes",
    };

    private static string Refused(CorpusMoveRefusal refusal) => refusal switch
    {
        CorpusMoveRefusal.NotEmpty => "Settings_TheFolderIsNotEmpty".GetLocalized(),
        CorpusMoveRefusal.InsidePackageData => "Settings_ThatFolderGoesOnUninstall".GetLocalized(),
        CorpusMoveRefusal.Nested => "Settings_OneFolderIsInsideTheOther".GetLocalized(),
        CorpusMoveRefusal.WorkPending => "Settings_WorkMustFinishFirst".GetLocalized(),
        _ => "Settings_ARecordingIsWaitingToBeDecided".GetLocalized(),
    };

    private static string Named(ExportKind kind) => kind switch
    {
        ExportKind.Audio => "Settings_ExportsAudio".GetLocalized(),
        ExportKind.Transcripts => "Settings_ExportsTranscripts".GetLocalized(),
        ExportKind.Summaries => "Settings_ExportsSummaries".GetLocalized(),
        _ => "Settings_ExportsHandCorrections".GetLocalized(),
    };
}
