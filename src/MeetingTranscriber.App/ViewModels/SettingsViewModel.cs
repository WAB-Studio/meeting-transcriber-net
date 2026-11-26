using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Export;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Recording;

using Microsoft.UI;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class SettingsViewModel(
    AppSession session,
    SettingsService settings,
    ClaudeCodeService claudeCode,
    DeepgramKey deepgramKey,
    ThemeChoice themeChoice,
    ApplicationHome home,
    PickerService pickers,
    IMessenger messenger) : ObservableObject
{
    private static readonly UiLanguage[] Languages = Enum.GetValues<UiLanguage>();
    private static readonly AppTheme[] Themes = Enum.GetValues<AppTheme>();
    private static readonly SummaryModel[] Models = Enum.GetValues<SummaryModel>();
    private static readonly SummaryEffort[] Efforts = Enum.GetValues<SummaryEffort>();
    private static readonly AfterARecording[] Afters = [AfterARecording.TranscribeAndSummarise, AfterARecording.Transcribe, AfterARecording.DoNothing];

    private readonly CancellationTokenSource _closing = new();
    private WindowId _window;
    private CorpusPreferences? _saved;
    private AppTheme _theme;
    private bool? _keyIsKept;
    private bool _corpusIsHeld;
    private DirectoryInfo? _moveTo;
    private SummaryAvailability? _claudeCode;
    private bool _claudeCodeTested;
    private int _claudeCodeAsk;

    public bool ARecordingIsUnderWay { get; set; }

    public Func<Task<Action>>? StopTheRunner { get; set; }

    public bool MayGoBack => !IsMoving;

    public bool IsIdle => !IsMoving;

    public bool IsWhole => !IsFirstStep;

    public bool PreferencesAreLive => HasFolder && _saved is not null;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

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

    public void Open(WindowId window)
    {
        _window = window;
        Load();

        if (HasFolder && _saved is { Me.Length: 0 })
        {
            IsOpen = true;
            IsFirstStep = true;
            Render();
        }
    }

    public async void Show()
    {
        IsOpen = true;
        IsFirstStep = false;
        Status = null;
        _claudeCode = null;
        _claudeCodeTested = false;
        Load();
        Render();
        await CheckClaudeCodeAsync();
    }

    public void Close()
    {
        IsOpen = false;
        IsFirstStep = false;
        Status = null;
        CancelMove();
        Key = string.Empty;
    }

    public void Closing() => _closing.Cancel();

    public void Refresh() => Render();

    [RelayCommand]
    public void GoBack()
    {
        if (!IsMoving)
        {
            messenger.Send(new SettingsLeft());
        }
    }

    partial void OnIsMovingChanged(bool value) => messenger.Send(new MayGoBackChanged());

    partial void OnAfterIndexChanged(int value)
    {
        if (value >= 0 && _saved is { } saved && Afters[value] != saved.AfterARecording)
        {
            var chosen = Afters[value];
            _ = SaveAsync(saved with { AfterARecording = chosen }, (corpus, at) => corpus.WhenARecordingEnds(chosen, at));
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

    partial void OnLanguageIndexChanged(int value)
    {
        if (value >= 0 && Languages[value] != session.Language)
        {
            messenger.Send(new LanguageChosen(Languages[value]));
        }
    }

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
            Say(UiTexts.TheThemeWasNotRemembered);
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
            Say(UiTexts.ThatDidNotGoThrough, unread.Message);
        }

        OnPropertyChanged(nameof(PreferencesAreLive));
        ExportCommand.NotifyCanExecuteChanged();
        Me = _saved?.Me ?? string.Empty;
    }

    private void Render()
    {
        Title = Text(IsFirstStep ? UiTexts.GetStarted : UiTexts.Settings);

        LanguageOptions = [.. Languages.Select(language => Text(UiLanguages.Endonym(language)))];
        LanguageIndex = Array.IndexOf(Languages, session.Language);
        ThemeOptions = [.. Themes.Select(theme => Text(Named(theme)))];
        ThemeIndex = Array.IndexOf(Themes, _theme);
        ModelOptions = [.. Models.Select(model => Text(Named(model)))];
        ModelIndex = _saved is null ? -1 : Array.IndexOf(Models, _saved.Model);
        EffortOptions = [.. Efforts.Select(effort => Text(Named(effort)))];
        EffortIndex = _saved is null ? -1 : Array.IndexOf(Efforts, _saved.Effort);
        AfterIndex = _saved is null ? -1 : Array.IndexOf(Afters, _saved.AfterARecording);

        KeyState = Text(_keyIsKept switch
        {
            true => UiTexts.ADeepgramKeyIsKept,
            false => UiTexts.NoDeepgramKeyIsKept,
            null => UiTexts.WhetherADeepgramKeyIsKeptIsUnknown,
        });
        KeyMayBeRemoved = _keyIsKept is not false;

        var corpus = session.Corpus;
        CorpusPath = corpus?.Refusal is { } refusal ? Text(Refused(refusal), corpus.Path) : corpus?.Path;
        MoveText = _moveTo is null ? null : Text(UiTexts.TheMeetingsMoveTo, _moveTo.FullName);

        LastExport = _saved?.LastExport is { } last
            ? Text(
                UiTexts.LastExport,
                DisplayFormatter.Beside([
                    DisplayFormatter.At(last.At),
                    last.Meetings == 1 ? Text(UiTexts.OneMeeting) : Text(UiTexts.MeetingsCounted, last.Meetings),
                    .. last.Kinds.Select(kind => Text(Named(kind)))]),
                last.Folder)
            : null;

        RenderClaudeCode();
    }

    private void RenderClaudeCode()
    {
        ClaudeCodePath = claudeCode.Executable()?.FullName;
        UiText? said = _claudeCode?.Is switch
        {
            Availability.Answers => _claudeCodeTested ? UiTexts.ClaudeCodeAnswers : null,
            Availability.NotOnThisMachine => UiTexts.ClaudeCodeIsNotOnThisMachine,
            Availability.DoesNotAnswer => UiTexts.ClaudeCodeDidNotAnswer,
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
            Say(UiTexts.ThatDidNotGoThrough, refused.Message);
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
            Say(UiTexts.WhoIsUsingThisWasNotKept);
            return;
        }

        _saved = (_saved ?? CorpusPreferences.Default) with { Me = name };
        Me = name;
        Say(UiTexts.WhoIsUsingThisIsKept, name);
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
            Say(refused.Refusal == DeepgramKeyRefusal.NothingInIt ? UiTexts.ThatIsNotADeepgramKey : UiTexts.ThisMachineWouldNotKeepTheKey);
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
            Say(UiTexts.TheDeepgramKeyWasNotRemoved);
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
            Say(UiTexts.ThatDidNotGoThrough, refused.Message);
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

        if (ARecordingIsUnderWay)
        {
            Say(UiTexts.AMeetingIsBeingRecorded);
            return;
        }

        var stopping = _closing.Token;
        Action? carryOn = null;
        IsMoving = true;
        Say(UiTexts.Moving);

        try
        {
            if (StopTheRunner is { } stop)
            {
                carryOn = await stop();
            }

            await Task.Run(() => CorpusMove.Copy(from, to, stopping, whenWhole: () => home.Corpus.Choose(to)), stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return;
        }
        catch (Exception failed) when (failed is CorpusMoveRefused || ScreenFailures.Reportable(failed))
        {
            IsMoving = false;
            if (failed is CorpusMoveRefused refused)
            {
                Say(Refused(refused.Refusal));
            }
            else
            {
                Say(UiTexts.TheMeetingsCouldNotBeMoved, failed.Message);
            }

            carryOn?.Invoke();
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
        CorpusExported exported;

        try
        {
            exported = await settings.ExportAsync(folder, into.FullName, kinds, at);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say(UiTexts.ThatDidNotGoThrough, refused.Message);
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
            Say(UiTexts.OneFileWasNotThere, index);
        }
        else if (exported.LeftOut.Count > 1)
        {
            Say(UiTexts.SomeFilesWereNotThere, exported.LeftOut.Count, index);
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
            executable = await pickers.PickFileAsync(_window, ".exe", ".cmd");
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Say(UiTexts.TheFilePickerDidNotOpen);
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
            Say(UiTexts.ThatDidNotGoThrough, refused.Message);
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
            return await pickers.PickFolderAsync(_window);
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Say(UiTexts.TheFolderPickerDidNotOpen);
            return null;
        }
    }

    private string Text(UiText text, params object?[] values) => session.Text(text, values);

    private void Say(UiText text, params object?[] values) => Status = Text(text, values);

    private static UiText Refused(CorpusRefusal refusal) => refusal switch
    {
        CorpusRefusal.SettingSaysNothingUsable => UiTexts.TheSettingSaysNothingUsable,
        CorpusRefusal.FolderDoesNotAnswer => UiTexts.TheCorpusFolderDidNotAnswer,
        CorpusRefusal.NoCorpusInTheFolder => UiTexts.ThereIsNoCorpusInThatFolder,
        _ => UiTexts.TheCorpusFolderGoesWhenThePackageDoes,
    };

    private static UiText Refused(CorpusMoveRefusal refusal) => refusal switch
    {
        CorpusMoveRefusal.NotEmpty => UiTexts.TheFolderIsNotEmpty,
        CorpusMoveRefusal.GoesWhenThePackageDoes => UiTexts.ThatFolderGoesOnUninstall,
        CorpusMoveRefusal.InsideTheOther => UiTexts.OneFolderIsInsideTheOther,
        CorpusMoveRefusal.WorkPending => UiTexts.WorkMustFinishFirst,
        _ => UiTexts.ARecordingIsWaitingToBeDecided,
    };

    private static UiText Named(SummaryModel model) => model switch
    {
        SummaryModel.Opus => UiTexts.SummaryModelOpus,
        SummaryModel.Haiku => UiTexts.SummaryModelHaiku,
        SummaryModel.Fable => UiTexts.SummaryModelFable,
        _ => UiTexts.SummaryModelSonnet,
    };

    private static UiText Named(SummaryEffort effort) => effort switch
    {
        SummaryEffort.Medium => UiTexts.EffortMedium,
        SummaryEffort.Low => UiTexts.EffortLow,
        _ => UiTexts.EffortHigh,
    };

    private static UiText Named(AppTheme theme) => theme switch
    {
        AppTheme.Light => UiTexts.ThemeLight,
        AppTheme.Dark => UiTexts.ThemeDark,
        _ => UiTexts.ThemeSystem,
    };

    private static UiText Named(ExportKind kind) => kind switch
    {
        ExportKind.Audio => UiTexts.ExportsAudio,
        ExportKind.Transcripts => UiTexts.ExportsTranscripts,
        ExportKind.Summaries => UiTexts.ExportsSummaries,
        _ => UiTexts.ExportsHandCorrections,
    };
}
