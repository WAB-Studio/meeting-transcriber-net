using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Export;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class SettingsViewModel(
    AppSession session,
    SettingsService settings,
    ClaudeCodeService claudeCode,
    DeepgramKey deepgramKey,
    ThemeChoice themeChoice,
    ApplicationHome home,
    PickerService pickers,
    JobRunnerService jobRunner,
    INavigationService navigation,
    LanguageService languages,
    IMessenger messenger) : ObservableObject, INavigationAware
{
    private static readonly AppTheme[] Themes = Enum.GetValues<AppTheme>();
    private static readonly SummaryModel[] Models = Enum.GetValues<SummaryModel>();
    private static readonly SummaryEffort[] Efforts = Enum.GetValues<SummaryEffort>();
    private static readonly PostRecordingAction[] Afters = [PostRecordingAction.TranscribeAndSummarise, PostRecordingAction.Transcribe, PostRecordingAction.DoNothing];

    private CorpusPreferences? _saved;
    private AppTheme _theme;
    private bool? _keyIsKept;
    private bool _corpusIsHeld;
    private DirectoryInfo? _moveTo;
    private SummaryAvailability? _claudeCode;
    private bool _claudeCodeTested;
    private int _claudeCodeAsk;

    public bool IsIdle => !IsMoving;

    public bool IsWhole => !IsFirstStep;

    public bool PreferencesAreLive => HasFolder && _saved is not null;

    public bool IsOpen { get; private set; }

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

    public async void OnNavigatedTo(object? parameter)
    {
        IsOpen = true;
        IsFirstStep = parameter is true;
        Status = null;
        _claudeCode = null;
        _claudeCodeTested = false;
        Load();
        Render();
        await CheckClaudeCodeAsync();
    }

    public bool CanNavigateFrom() => !IsMoving;

    public void OnNavigatedFrom(bool goingBack)
    {
        IsOpen = false;
        IsFirstStep = false;
        Status = null;
        CancelMove();
        Key = string.Empty;
    }

    public void Refresh() => Render();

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
        if (value < 0 || Themes[value] == _theme)
        {
            return;
        }

        _theme = Themes[value];
        messenger.Send(new ThemeChosen(_theme));

        try
        {
            themeChoice.Write(_theme);
            Status = null;
        }
        catch (Exception unwritable) when (ScreenFailures.Reportable(unwritable))
        {
            Say("Settings_TheThemeWasNotRemembered".GetLocalized());
        }
    }

    private void Load()
    {
        var folder = session.Corpus?.Folder;
        HasFolder = folder is not null;
        _corpusIsHeld = folder is not null && session.Corpus?.Refusal is null && CorpusDatabase.HoldsACorpus(folder);
        _theme = themeChoice.Read();
        ReadTheKey();

        try
        {
            _saved = folder is null ? CorpusPreferences.Default : settings.Read(folder);
        }
        catch (Exception unread) when (ScreenFailures.Reportable(unread))
        {
            _saved = null;
            Say("Common_ThatDidNotGoThrough".GetLocalized(), unread.Message);
        }

        OnPropertyChanged(nameof(PreferencesAreLive));
        ExportCommand.NotifyCanExecuteChanged();
        Me = _saved?.Me ?? string.Empty;
    }

    private void Render()
    {
        Title = Text(IsFirstStep ? "Settings_GetStarted".GetLocalized() : "Common_Settings".GetLocalized());

        LanguageOptions = languages.Options;
        LanguageIndex = languages.CurrentIndex;
        ThemeOptions = [.. Themes.Select(theme => Text(Named(theme)))];
        ThemeIndex = Array.IndexOf(Themes, _theme);
        ModelOptions = [.. Models.Select(model => Text(Named(model)))];
        ModelIndex = _saved is null ? -1 : Array.IndexOf(Models, _saved.Model);
        EffortOptions = [.. Efforts.Select(effort => Text(Named(effort)))];
        EffortIndex = _saved is null ? -1 : Array.IndexOf(Efforts, _saved.Effort);
        AfterIndex = _saved is null ? -1 : Array.IndexOf(Afters, _saved.PostRecordingAction);

        KeyState = Text(_keyIsKept switch
        {
            true => "Settings_ADeepgramKeyIsKept".GetLocalized(),
            false => "Settings_NoDeepgramKeyIsKept".GetLocalized(),
            null => "Settings_WhetherADeepgramKeyIsKeptIsUnknown".GetLocalized(),
        });
        KeyMayBeRemoved = _keyIsKept is not false;

        var corpus = session.Corpus;
        CorpusPath = corpus?.Refusal is { } refusal ? Text(Refused(refusal), corpus.Path) : corpus?.Path;
        MoveText = _moveTo is null ? null : Text("Settings_TheMeetingsMoveTo".GetLocalized(), _moveTo.FullName);

        LastExport = _saved?.LastExport is { } last
            ? Text(
                "Settings_LastExport".GetLocalized(),
                DisplayFormatter.Beside([
                    DisplayFormatter.At(last.At),
                    last.Meetings == 1 ? Text("Common_OneMeeting".GetLocalized()) : Text("Common_MeetingsCounted".GetLocalized(), last.Meetings),
                    .. last.Kinds.Select(kind => Text(Named(kind)))]),
                last.Folder)
            : null;

        RenderClaudeCode();
    }

    private void RenderClaudeCode()
    {
        ClaudeCodePath = claudeCode.Executable()?.FullName;
        string? said = _claudeCode?.Is switch
        {
            Availability.Answers => _claudeCodeTested ? "Settings_ClaudeCodeAnswers".GetLocalized() : null,
            Availability.NotOnThisMachine => "Settings_ClaudeCodeIsNotOnThisMachine".GetLocalized(),
            Availability.DoesNotAnswer => "Settings_ClaudeCodeDidNotAnswer".GetLocalized(),
            _ => null,
        };
        ClaudeCodeStatus = said is null ? null : Text(said, _claudeCode?.Said);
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
            Say("Common_ThatDidNotGoThrough".GetLocalized(), refused.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanKeepMe))]
    private async Task KeepMeAsync()
    {
        var name = Me.Trim();

        try
        {
            await settings.KeepMeAsync(session.Corpus!.Folder!, name);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say("Settings_WhoIsUsingThisWasNotKept".GetLocalized());
            return;
        }

        _saved = (_saved ?? CorpusPreferences.Default) with { Me = name };
        Me = name;
        Say("Settings_WhoIsUsingThisIsKept".GetLocalized(), name);
    }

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
            Say(refused.Refusal == DeepgramKeyRefusal.NothingInIt ? "Settings_ThatIsNotADeepgramKey".GetLocalized() : "Settings_ThisMachineWouldNotKeepTheKey".GetLocalized());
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

        if (_keyIsKept is false)
        {
            Status = null;
        }
        else
        {
            Say("Settings_TheDeepgramKeyWasNotRemoved".GetLocalized());
        }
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

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        if (await PickFolderAsync() is not { } folder)
        {
            return;
        }

        var inspected = CorpusLocation.Inspect(folder);

        if (inspected.Refusal is { } refusal)
        {
            if (refusal == CorpusRefusal.NoCorpusInTheFolder && MayMoveInto(folder))
            {
                _moveTo = folder;
                RemoveTheOldCopy = false;
                Status = null;
                Render();
            }
            else
            {
                Say(Refused(refusal), inspected.Path);
            }

            return;
        }

        try
        {
            await Task.Run(() => home.Corpus.Choose(folder));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say("Common_ThatDidNotGoThrough".GetLocalized(), refused.Message);
            return;
        }

        messenger.Send(new CorpusChosen());
    }

    private bool MayMoveInto(DirectoryInfo folder)
    {
        if (session.Corpus?.Folder is not { } current || !CorpusDatabase.HoldsACorpus(current))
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

    [RelayCommand]
    private async Task MoveAsync()
    {
        if (_moveTo is not { } to || session.Corpus?.Folder is not { } from)
        {
            return;
        }

        if (session.IsRecording)
        {
            Say("Settings_AMeetingIsBeingRecorded".GetLocalized());
            return;
        }

        IsMoving = true;
        Say("Settings_Moving".GetLocalized());

        try
        {
            await jobRunner.StopAsync();
            await Task.Run(() => CorpusMove.Copy(from, to, CancellationToken.None, whenWhole: () => home.Corpus.Choose(to)));
        }
        catch (Exception failed) when (failed is CorpusMoveException || ScreenFailures.Reportable(failed))
        {
            IsMoving = false;
            if (failed is CorpusMoveException refused)
            {
                Say(Refused(refused.Refusal));
            }
            else
            {
                Say("Settings_TheMeetingsCouldNotBeMoved".GetLocalized(), failed.Message);
            }

            jobRunner.Start();
            return;
        }

        IsMoving = false;
        Status = null;
        CancelMove();
        messenger.Send(new MeetingsMoved(from, to, RemoveTheOldCopy));
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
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
            Say("Common_ThatDidNotGoThrough".GetLocalized(), refused.Message);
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
            Say("Settings_OneFileWasNotThere".GetLocalized(), index);
        }
        else if (exported.LeftOut.Count > 1)
        {
            Say("Settings_SomeFilesWereNotThere".GetLocalized(), exported.LeftOut.Count, index);
        }
    }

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
    private async Task TestClaudeCodeAsync()
    {
        _claudeCodeTested = true;
        await CheckClaudeCodeAsync();
    }

    [RelayCommand]
    private async Task ChangeClaudeCodeAsync()
    {
        FileInfo? executable;

        try
        {
            executable = await pickers.PickFileAsync(".exe", ".cmd");
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Say("Settings_TheFilePickerDidNotOpen".GetLocalized());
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
            Say("Common_ThatDidNotGoThrough".GetLocalized(), refused.Message);
            return;
        }

        Status = null;
        _claudeCode = null;
        _claudeCodeTested = false;
        RenderClaudeCode();
        await CheckClaudeCodeAsync();
    }

    private async Task CheckClaudeCodeAsync()
    {
        var ask = ++_claudeCodeAsk;
        var availability = await Task.Run(() => claudeCode.Provider().IsAvailableAsync(CancellationToken.None));

        if (IsOpen && ask == _claudeCodeAsk)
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
            Say("Settings_TheFolderPickerDidNotOpen".GetLocalized());
            return null;
        }
    }

    private string Text(string text, params object?[] values) => string.Format(CultureInfo.CurrentCulture, text, values);

    private void Say(string text, params object?[] values) => Status = Text(text, values);

    private static string Refused(CorpusRefusal refusal) => refusal switch
    {
        CorpusRefusal.SettingSaysNothingUsable => "Settings_TheSettingSaysNothingUsable".GetLocalized(),
        CorpusRefusal.FolderDoesNotAnswer => "Settings_TheCorpusFolderDidNotAnswer".GetLocalized(),
        CorpusRefusal.NoCorpusInTheFolder => "Settings_ThereIsNoCorpusInThatFolder".GetLocalized(),
        _ => "Settings_TheCorpusFolderGoesWhenThePackageDoes".GetLocalized(),
    };

    private static string Refused(CorpusMoveRefusal refusal) => refusal switch
    {
        CorpusMoveRefusal.NotEmpty => "Settings_TheFolderIsNotEmpty".GetLocalized(),
        CorpusMoveRefusal.GoesWhenThePackageDoes => "Settings_ThatFolderGoesOnUninstall".GetLocalized(),
        CorpusMoveRefusal.InsideTheOther => "Settings_OneFolderIsInsideTheOther".GetLocalized(),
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
