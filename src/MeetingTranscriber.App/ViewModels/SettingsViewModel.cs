using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Export;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class SettingsViewModel(
    AppSession session,
    ISettingsService settings,
    IClaudeCodeService claudeCode,
    IDeepgramKey deepgramKey,
    IThemeService themes,
    IPickerService pickers,
    IJobRunnerService jobRunner,
    INavigationService navigation,
    ILanguageService languages,
    IMessenger messenger,
    CommandGuard guard) : ObservableObject, INavigationAware
{
    private static readonly AppTheme[] Themes = Enum.GetValues<AppTheme>();
    private static readonly SummaryModel[] Models = Enum.GetValues<SummaryModel>();
    private static readonly SummaryEffort[] Efforts = Enum.GetValues<SummaryEffort>();
    private static readonly PostRecordingAction[] Afters = [PostRecordingAction.TranscribeAndSummarise, PostRecordingAction.Transcribe, PostRecordingAction.DoNothing];

    private CorpusPreferences? _saved;
    private bool? _keyIsKept;
    private bool _corpusIsHeld;
    private DirectoryInfo? _moveTo;
    private SummaryAvailability? _claudeCode;
    private bool _claudeCodeTested;
    private int _claudeCodeAsk;
    private bool _isOpen;

    public bool IsIdle => !IsMoving;

    public bool IsWhole => !IsFirstStep;

    public bool PreferencesAreLive => HasFolder && _saved is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWhole))]
    public partial bool IsFirstStep { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsMoving { get; private set; }

    [ObservableProperty]
    public partial string? Title { get; private set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreferencesAreLive))]
    [NotifyCanExecuteChangedFor(nameof(KeepMeCommand))]
    public partial bool HasFolder { get; private set; }

    [ObservableProperty]
    public partial int AfterIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? ModelOptions { get; private set; }

    [ObservableProperty]
    public partial int ModelIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? EffortOptions { get; private set; }

    [ObservableProperty]
    public partial int EffortIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? LanguageOptions { get; private set; }

    [ObservableProperty]
    public partial int LanguageIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? ThemeOptions { get; private set; }

    [ObservableProperty]
    public partial int ThemeIndex { get; set; } = -1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepMeCommand))]
    public partial string Me { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepKeyCommand))]
    public partial string Key { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? KeyState { get; private set; }

    [ObservableProperty]
    public partial bool KeyMayBeRemoved { get; private set; }

    [ObservableProperty]
    public partial string? CorpusPath { get; private set; }

    [ObservableProperty]
    public partial string? MoveText { get; private set; }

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
    public partial string? LastExport { get; private set; }

    [ObservableProperty]
    public partial string? ClaudeCodePath { get; private set; }

    [ObservableProperty]
    public partial string? ClaudeCodeStatus { get; private set; }

    public void OnNavigatedTo(object? parameter)
    {
        _isOpen = true;
        IsFirstStep = parameter is true;
        Status = null;
        _claudeCode = null;
        _claudeCodeTested = false;
        Load();
        Render();
        _ = CheckClaudeCodeAsync();
    }

    public bool CanNavigateFrom() => !IsMoving;

    public void OnNavigatedFrom(bool goingBack)
    {
        _isOpen = false;
        IsFirstStep = false;
        Status = null;
        CancelMove();
        Key = string.Empty;
    }

    [RelayCommand]
    private void GoBack() => navigation.GoBack();

    partial void OnAfterIndexChanged(int value)
    {
        if (value >= 0 && _saved is { } saved && Afters[value] != saved.PostRecordingAction)
        {
            var chosen = Afters[value];
            _ = SaveAsync(saved with { PostRecordingAction = chosen }, (corpus, at) => corpus.WhenARecordingEnds(chosen, at));
        }
    }

    partial void OnModelIndexChanged(int value)
    {
        if (value >= 0 && _saved is { } saved && Models[value] != saved.Model)
        {
            var chosen = Models[value];
            _ = SaveAsync(saved with { Model = chosen }, (corpus, at) => corpus.SummaryModel(chosen, at));
        }
    }

    partial void OnEffortIndexChanged(int value)
    {
        if (value >= 0 && _saved is { } saved && Efforts[value] != saved.Effort)
        {
            var chosen = Efforts[value];
            _ = SaveAsync(saved with { Effort = chosen }, (corpus, at) => corpus.SummaryEffort(chosen, at));
        }
    }

    partial void OnLanguageIndexChanged(int value) => languages.Choose(value);

    partial void OnThemeIndexChanged(int value)
    {
        if (value < 0 || Themes[value] == themes.Theme)
        {
            return;
        }

        try
        {
            themes.Choose(Themes[value]);
            Status = null;
        }
        catch (Exception unwritable) when (ScreenFailures.Reportable(unwritable))
        {
            Status = "Settings_TheThemeWasNotRemembered".GetLocalized();
        }
    }

    private void Load()
    {
        var folder = session.Corpus?.Folder;
        HasFolder = folder is not null;
        _corpusIsHeld = folder is not null && session.Corpus?.Refusal is null && settings.HoldsACorpus(folder);
        ReadTheKey();

        try
        {
            _saved = folder is null ? CorpusPreferences.Default : settings.Read(folder);
        }
        catch (Exception unread) when (ScreenFailures.Reportable(unread))
        {
            _saved = null;
            Status = "Common_ThatDidNotGoThrough".GetLocalized(unread.Message);
        }

        OnPropertyChanged(nameof(PreferencesAreLive));
        ExportCommand.NotifyCanExecuteChanged();
        Me = _saved?.Me ?? string.Empty;
    }

    private void Render()
    {
        Title = IsFirstStep ? "Settings_GetStarted".GetLocalized() : "Common_Settings".GetLocalized();

        LanguageOptions = languages.Options;
        LanguageIndex = languages.CurrentIndex;
        ThemeOptions = [.. Themes.Select(Named)];
        ThemeIndex = Array.IndexOf(Themes, themes.Theme);
        ModelOptions = [.. Models.Select(Named)];
        ModelIndex = _saved is null ? -1 : Array.IndexOf(Models, _saved.Model);
        EffortOptions = [.. Efforts.Select(Named)];
        EffortIndex = _saved is null ? -1 : Array.IndexOf(Efforts, _saved.Effort);
        AfterIndex = _saved is null ? -1 : Array.IndexOf(Afters, _saved.PostRecordingAction);

        KeyState = _keyIsKept switch
        {
            true => "Settings_ADeepgramKeyIsKept".GetLocalized(),
            false => "Settings_NoDeepgramKeyIsKept".GetLocalized(),
            null => "Settings_WhetherADeepgramKeyIsKeptIsUnknown".GetLocalized(),
        };
        KeyMayBeRemoved = _keyIsKept is not false;

        var corpus = session.Corpus;
        CorpusPath = corpus?.Refusal is { } refusal ? Refused(refusal).GetLocalized(corpus.Path) : corpus?.Path;
        MoveText = _moveTo is null ? null : "Settings_TheMeetingsMoveTo".GetLocalized(_moveTo.FullName);

        LastExport = _saved?.LastExport is { } last
            ? "Settings_LastExport".GetLocalized(
                DisplayFormatter.Beside([
                    DisplayFormatter.At(last.At),
                    last.Meetings == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(last.Meetings),
                    .. last.Kinds.Select(Named)]),
                last.Folder)
            : null;

        RenderClaudeCode();
    }

    private void RenderClaudeCode()
    {
        ClaudeCodePath = claudeCode.Executable()?.FullName;
        var said = _claudeCode?.Is switch
        {
            Availability.Answers => _claudeCodeTested ? "Settings_ClaudeCodeAnswers" : null,
            Availability.NotOnThisMachine => "Settings_ClaudeCodeIsNotOnThisMachine",
            Availability.DoesNotAnswer => "Settings_ClaudeCodeDidNotAnswer",
            _ => null,
        };
        ClaudeCodeStatus = said?.GetLocalized(_claudeCode?.Said);
    }

    private async Task SaveAsync(CorpusPreferences wanted, Action<CorpusSettings, UtcTimestamp> write)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        _saved = wanted;

        try
        {
            await settings.SaveAsync(folder, write);
            Status = null;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Load();
            Render();
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanKeepMe))]
    private Task KeepMeAsync() => guard.RunAsync(async () =>
    {
        var name = Me.Trim();

        try
        {
            await settings.KeepMeAsync(session.Corpus!.Folder!, name);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Settings_WhoIsUsingThisWasNotKept".GetLocalized();
            return;
        }

        _saved = (_saved ?? CorpusPreferences.Default) with { Me = name };
        Me = name;
        Status = "Settings_WhoIsUsingThisIsKept".GetLocalized(name);
    });

    private bool CanKeepMe() => HasFolder && Me.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanKeepKey))]
    private void KeepKey()
    {
        try
        {
            deepgramKey.Keep(Key);
            Status = null;
        }
        catch (DeepgramKeyException refused)
        {
            Status = refused.Refusal == DeepgramKeyRefusal.NothingInIt
                ? "Settings_ThatIsNotADeepgramKey".GetLocalized()
                : "Settings_ThisMachineWouldNotKeepTheKey".GetLocalized();
        }
        finally
        {
            Key = string.Empty;
        }

        ReadTheKey();
        Render();
    }

    private bool CanKeepKey() => Key.Length > 0;

    [RelayCommand]
    private void RemoveKey()
    {
        try
        {
            deepgramKey.Forget();
        }
        catch (DeepgramKeyException)
        {
        }

        ReadTheKey();
        Render();
        Status = _keyIsKept is false ? null : "Settings_TheDeepgramKeyWasNotRemoved".GetLocalized();
    }

    private void ReadTheKey()
    {
        try
        {
            _keyIsKept = deepgramKey.IsThere;
        }
        catch (DeepgramKeyException)
        {
            _keyIsKept = null;
        }
    }

    // A folder that holds a corpus is switched to; an empty one, over a corpus that opened, is offered a move.
    [RelayCommand]
    private Task ChangeFolderAsync() => guard.RunAsync(async () =>
    {
        if (await PickFolderAsync() is not { } folder)
        {
            return;
        }

        var inspected = settings.Inspect(folder);

        if (inspected.Refusal is { } refusal)
        {
            if (refusal == CorpusRefusal.NoCorpus && MayMoveInto(folder))
            {
                _moveTo = folder;
                RemoveTheOldCopy = false;
                Status = null;
                Render();
            }
            else
            {
                Status = Refused(refusal).GetLocalized(inspected.Path);
            }

            return;
        }

        try
        {
            await settings.ChooseCorpusAsync(folder);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return;
        }

        messenger.Send(new CorpusChanged());
    });

    // Only into a folder that holds nothing at all, so a move cannot mix a corpus into somebody's files.
    private bool MayMoveInto(DirectoryInfo folder)
    {
        if (session.Corpus?.Folder is not { } current || !settings.HoldsACorpus(current))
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
    private void CancelMove()
    {
        _moveTo = null;
        MoveText = null;
    }

    // Moving the corpus: not under a recording, and with the job runner stopped so nothing writes the
    // folder being left. The setting points at the copy only once it is proven whole; on any failure the
    // old corpus stays in use and the runner starts again over it.
    [RelayCommand]
    private Task MoveAsync() => guard.RunAsync(async () =>
    {
        if (_moveTo is not { } to || session.Corpus?.Folder is not { } from)
        {
            return;
        }

        if (session.IsRecording)
        {
            Status = "Settings_AMeetingIsBeingRecorded".GetLocalized();
            return;
        }

        IsMoving = true;
        Status = "Settings_Moving".GetLocalized();
        var moved = false;

        // Whatever fails, unexpected included, the screen is usable again and the runner restarts over the old corpus.
        try
        {
            await jobRunner.PauseAsync();
            await settings.MoveCorpusAsync(from, to);
            moved = true;
        }
        catch (Exception failed) when (failed is CorpusMoveException || ScreenFailures.Reportable(failed))
        {
            Status = failed is CorpusMoveException refused
                ? Refused(refused.Refusal)
                : "Settings_TheMeetingsCouldNotBeMoved".GetLocalized(failed.Message);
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

        Status = null;
        CancelMove();
        messenger.Send(new CorpusChanged(RemoveTheOldCopy ? (from, to) : null));
    });

    [RelayCommand(CanExecute = nameof(CanExport))]
    private Task ExportAsync() => guard.RunAsync(async () =>
    {
        if (session.Corpus?.Folder is not { } folder || await PickFolderAsync() is not { } into)
        {
            return;
        }

        var kinds = Ticked();
        var at = settings.Now();
        CorpusExportResult exported;

        try
        {
            exported = await settings.ExportAsync(folder, into.FullName, kinds, at);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return;
        }

        _saved = (_saved ?? CorpusPreferences.Default) with
        {
            LastExport = new LastExport(at, [.. kinds.Order()], exported.Meetings, exported.Folder.FullName),
        };
        Status = null;
        Render();

        var index = Path.Combine(exported.Folder.FullName, CorpusExport.IndexName);
        if (exported.LeftOut.Count == 1)
        {
            Status = "Settings_OneFileWasNotThere".GetLocalized(index);
        }
        else if (exported.LeftOut.Count > 1)
        {
            Status = "Settings_SomeFilesWereNotThere".GetLocalized(exported.LeftOut.Count, index);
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

    [RelayCommand]
    private Task TestClaudeCodeAsync() => guard.RunAsync(async () =>
    {
        _claudeCodeTested = true;
        await CheckClaudeCodeAsync();
    });

    [RelayCommand]
    private Task ChangeClaudeCodeAsync() => guard.RunAsync(async () =>
    {
        FileInfo? executable;

        try
        {
            executable = await pickers.PickFileAsync(".exe", ".cmd");
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Status = "Settings_TheFilePickerDidNotOpen".GetLocalized();
            return;
        }

        if (executable is null)
        {
            return;
        }

        try
        {
            await Task.Run(() => claudeCode.Choose(executable));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return;
        }

        Status = null;
        _claudeCode = null;
        _claudeCodeTested = false;
        RenderClaudeCode();
        await CheckClaudeCodeAsync();
    });

    private async Task CheckClaudeCodeAsync()
    {
        var ask = ++_claudeCodeAsk;
        var availability = await Task.Run(() => claudeCode.Provider().IsAvailableAsync(CancellationToken.None));

        if (_isOpen && ask == _claudeCodeAsk)
        {
            _claudeCode = availability;
            RenderClaudeCode();
        }
    }

    private async Task<DirectoryInfo?> PickFolderAsync()
    {
        try
        {
            return await pickers.PickFolderAsync();
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Status = "Settings_TheFolderPickerDidNotOpen".GetLocalized();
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

    private static string Named(SummaryModel model) => model switch
    {
        SummaryModel.Opus => "Settings_SummaryModelOpus".GetLocalized(),
        SummaryModel.Haiku => "Settings_SummaryModelHaiku".GetLocalized(),
        SummaryModel.Fable => "Settings_SummaryModelFable".GetLocalized(),
        _ => "Settings_SummaryModelSonnet".GetLocalized(),
    };

    private static string Named(SummaryEffort effort) => effort switch
    {
        SummaryEffort.Medium => "Settings_EffortMedium".GetLocalized(),
        SummaryEffort.Low => "Settings_EffortLow".GetLocalized(),
        _ => "Settings_EffortHigh".GetLocalized(),
    };

    private static string Named(AppTheme theme) => theme switch
    {
        AppTheme.Light => "Settings_ThemeLight".GetLocalized(),
        AppTheme.Dark => "Settings_ThemeDark".GetLocalized(),
        _ => "Settings_ThemeSystem".GetLocalized(),
    };

    private static string Named(ExportKind kind) => kind switch
    {
        ExportKind.Audio => "Settings_ExportsAudio".GetLocalized(),
        ExportKind.Transcripts => "Settings_ExportsTranscripts".GetLocalized(),
        ExportKind.Summaries => "Settings_ExportsSummaries".GetLocalized(),
        _ => "Settings_ExportsHandCorrections".GetLocalized(),
    };
}
