using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Export;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Recording;

using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace MeetingTranscriber.App.Views;

public sealed partial class SettingsView : UserControl
{
    private static readonly UiLanguage[] Languages = Enum.GetValues<UiLanguage>();

    private static readonly SummaryModel[] Models = Enum.GetValues<SummaryModel>();

    private static readonly SummaryEffort[] Efforts = Enum.GetValues<SummaryEffort>();

    private static readonly AppTheme[] Themes = Enum.GetValues<AppTheme>();

    private CorpusFolder? _corpus;

    private WindowId _window;

    private UiLanguage _language;

    private AppTheme _theme = AppTheme.System;

    private bool _open;

    private bool _choosingAFolder;

    private DirectoryInfo? _offeredMoveTo;

    private bool _moving;

    private readonly CancellationTokenSource _movingStops = new();

    private bool _choosingClaudeCode;

    private bool _exporting;

    private LastExport? _lastExport;

    private SummaryAvailability? _claudeCode;

    private int _claudeCodeAsk;

    private WhoIsUsingThisRow _whoIsUsingThis = WhoIsUsingThisRow.Unread;

    private AfterARecording _afterARecording = AfterARecording.DoNothing;

    private bool _settledIsKnown = true;

    private AfterARecording _wantedAfterARecording = AfterARecording.DoNothing;

    private SummaryModel _summaryModel = SummaryModel.Sonnet;

    private SummaryModel _wantedSummaryModel = SummaryModel.Sonnet;

    private SummaryEffort _summaryEffort = SummaryEffort.High;

    private SummaryEffort _wantedSummaryEffort = SummaryEffort.High;

    private readonly LastChoice _afterARecordingChoice = new();

    private readonly LastChoice _summaryModelChoice = new();

    private readonly LastChoice _summaryEffortChoice = new();

    private readonly WritesInTurn _writes = new();

    private bool _firstStep;

    private bool _claudeCodeWasTested;

    private bool _filling;

    private readonly ScreenStatus _status = new();

    private bool? _aKeyIsKept;

    private bool _closed;

    public SettingsView() => InitializeComponent();

    public event EventHandler? Left;

    public event EventHandler<UiLanguage>? LanguageChosen;

    public event EventHandler? CorpusChosen;

    public event EventHandler<MeetingsMoved>? MeetingsMoved;

    public event EventHandler? MayGoBackChanged;

    public bool ARecordingIsUnderWay { get; set; }

    public Func<Task<Action>>? StopTheRunner { get; set; }

    public bool MayGoBack => !_moving;

    public bool IsOpen => _open;

    public void Open(CorpusFolder corpus, WindowId window)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The settings screen already has a corpus.");
        }

        _corpus = corpus;
        _window = window;

        ReadWhoIsUsingThis();

        if (!WhoIsUsingThis().IsAsking)
        {
            _status.Nothing();
            return;
        }

        _open = true;
        _firstStep = true;

        ReadWhatHappensWhenARecordingEnds();
        _aKeyIsKept = WhetherAKeyIsKept();
        _theme = ThemeChoice.OfThisUser().Read();

        FillTheLanguagePicker();
        FillTheThemePicker();
        FillTheModelPicker();
        FillTheEffortPicker();
        ShowWhatHappensWhenARecordingEnds();
        ShowWhoIsUsingThis();
        ShowTheKey();
        SayWhereTheCorpusIs();
        Arrange();
        Render();
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();

        FillTheLanguagePicker();
        FillTheThemePicker();
        FillTheModelPicker();
        FillTheEffortPicker();
        ShowWhatHappensWhenARecordingEnds();
        ShowWhoIsUsingThis();
        ShowTheKey();
        SayWhereTheCorpusIs();
        ShowTheExport();
        Arrange();
        Render();
    }

    public async void Show()
    {
        _open = true;
        _firstStep = false;
        _claudeCodeWasTested = false;
        _status.Nothing();
        _claudeCode = null;

        ReadWhatHappensWhenARecordingEnds();
        ReadWhoIsUsingThis();
        ReadTheLastExport();
        _aKeyIsKept = WhetherAKeyIsKept();
        _theme = ThemeChoice.OfThisUser().Read();

        FillTheLanguagePicker();
        FillTheThemePicker();
        FillTheModelPicker();
        FillTheEffortPicker();
        ShowWhatHappensWhenARecordingEnds();
        ShowWhoIsUsingThis();
        ShowTheKey();
        SayWhereTheCorpusIs();
        ShowTheExport();
        ShowWhereClaudeCodeIs();
        Arrange();
        Render();

        await CheckClaudeCodeAsync(++_claudeCodeAsk);
    }

    public void Close()
    {
        _open = false;
        _firstStep = false;
        _status.Nothing();
        StopOfferingTheMove();

        DeepgramKeyBox.Password = string.Empty;
        Render();
    }

    public void Closing()
    {
        _closed = true;
        _movingStops.Cancel();
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException(
            "The settings screen was never given a corpus, so it has nothing to answer about.");

    private void ReadWhatHappensWhenARecordingEnds()
    {
        _afterARecording = AfterARecording.DoNothing;
        _summaryModel = SummaryModel.Sonnet;
        _summaryEffort = SummaryEffort.High;
        _settledIsKnown = true;

        try
        {
            if (Corpus().Folder is { } folder && CorpusDatabase.HoldsACorpus(folder))
            {
                using var context = CorpusDatabase.Open(folder);
                var settings = new CorpusSettings(context);
                _afterARecording = settings.WhenARecordingEnds();
                _summaryModel = settings.SummaryModel();
                _summaryEffort = settings.SummaryEffort();
            }
        }
        catch (Exception wouldNotRead) when (ScreenFailures.Reportable(wouldNotRead))
        {
            _settledIsKnown = false;
            Say(UiTexts.ThatDidNotGoThrough, wouldNotRead.Message);
        }

        _wantedAfterARecording = _afterARecording;
        _wantedSummaryModel = _summaryModel;
        _wantedSummaryEffort = _summaryEffort;
    }

    private void ReadWhoIsUsingThis()
    {
        var name = string.Empty;

        if (Corpus().Folder is { } folder && ThereIsACorpus())
        {
            try
            {
                using var context = CorpusDatabase.Open(folder);
                name = new HumanLayer(context, TimeProvider.System).Me()?.DisplayName ?? string.Empty;
            }
            catch (Exception wouldNotRead) when (ScreenFailures.Reportable(wouldNotRead))
            {
                Say(UiTexts.WhoIsUsingThisCouldNotBeRead);
            }
        }

        _whoIsUsingThis = _whoIsUsingThis with
        {
            CorpusIsReachable = Corpus().Folder is not null,
            SomebodyHasSaid = name.Length > 0,
        };

        WhoIsUsingThisBox.Text = name;
    }

    private void ReadTheLastExport()
    {
        _lastExport = null;

        if (Corpus().Folder is not { } folder || !ThereIsACorpus())
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            _lastExport = new CorpusSettings(context).LastExportMade();
        }
        catch (Exception wouldNotRead) when (ScreenFailures.Reportable(wouldNotRead))
        {
            _lastExport = null;
        }
    }

    private bool ThereIsACorpus() =>
        Corpus().Folder is { } folder && CorpusDatabase.HoldsACorpus(folder);

    private WhoIsUsingThisRow WhoIsUsingThis() =>
        _whoIsUsingThis with { Typed = WhoIsUsingThisBox.Text };

    private void ShowWhoIsUsingThis()
    {
        var row = WhoIsUsingThis();
        WhoIsUsingThisBox.IsEnabled = row.FieldIsLive;
        WhoIsUsingThisButton.IsEnabled = row.MayBeKept;
    }

    private void ShowWhatHappensWhenARecordingEnds()
    {
        _filling = true;
        try
        {
            foreach (var answer in Enum.GetValues<AfterARecording>())
            {
                Offers(answer).IsChecked = _settledIsKnown && answer == _wantedAfterARecording;
            }
        }
        finally
        {
            _filling = false;
        }

        var live = Corpus().Folder is not null && _settledIsKnown;
        AfterARecordingOptions.IsEnabled = live;

        _filling = true;
        try
        {
            SummaryModelPicker.SelectedIndex = _settledIsKnown ? Array.IndexOf(Models, _wantedSummaryModel) : -1;
        }
        finally
        {
            _filling = false;
        }

        SummaryModelPicker.IsEnabled = live;

        _filling = true;
        try
        {
            EffortPicker.SelectedIndex = _settledIsKnown ? Array.IndexOf(Efforts, _wantedSummaryEffort) : -1;
        }
        finally
        {
            _filling = false;
        }

        EffortPicker.IsEnabled = live;
    }

    private void Arrange()
    {
        TitleText.Text = In(_firstStep ? UiTexts.GetStarted : UiTexts.Settings);

        var whole = _firstStep ? Visibility.Collapsed : Visibility.Visible;
        AppCard.Visibility = whole;
        FolderCard.Visibility = whole;
        ExportCard.Visibility = whole;
        ClaudeCodeCard.Visibility = whole;
        StartButton.Visibility = _firstStep ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FillTheModelPicker()
    {
        _filling = true;
        try
        {
            SummaryModelPicker.ItemsSource = Models.Select(offered => In(Named(offered))).ToArray();
            SummaryModelPicker.SelectedIndex = _settledIsKnown ? Array.IndexOf(Models, _wantedSummaryModel) : -1;
        }
        finally
        {
            _filling = false;
        }
    }

    private static UiText Named(SummaryModel model) => model switch
    {
        SummaryModel.Sonnet => UiTexts.SummaryModelSonnet,
        SummaryModel.Opus => UiTexts.SummaryModelOpus,
        SummaryModel.Haiku => UiTexts.SummaryModelHaiku,
        SummaryModel.Fable => UiTexts.SummaryModelFable,
        _ => throw new InvalidOperationException(
            $"This screen has no name for the model summaries are asked of: '{model}'."),
    };

    private void FillTheEffortPicker()
    {
        _filling = true;
        try
        {
            EffortPicker.ItemsSource = Efforts.Select(offered => In(Named(offered))).ToArray();
            EffortPicker.SelectedIndex = _settledIsKnown ? Array.IndexOf(Efforts, _wantedSummaryEffort) : -1;
        }
        finally
        {
            _filling = false;
        }
    }

    private static UiText Named(SummaryEffort effort) => effort switch
    {
        SummaryEffort.High => UiTexts.EffortHigh,
        SummaryEffort.Medium => UiTexts.EffortMedium,
        SummaryEffort.Low => UiTexts.EffortLow,
        _ => throw new InvalidOperationException(
            $"This screen has no name for the effort summaries are asked with: '{effort}'."),
    };

    private void FillTheThemePicker()
    {
        _filling = true;
        try
        {
            ThemePicker.ItemsSource = Themes.Select(offered => In(Named(offered))).ToArray();
            ThemePicker.SelectedIndex = Array.IndexOf(Themes, _theme);
        }
        finally
        {
            _filling = false;
        }
    }

    private static UiText Named(AppTheme theme) => theme switch
    {
        AppTheme.System => UiTexts.ThemeSystem,
        AppTheme.Light => UiTexts.ThemeLight,
        AppTheme.Dark => UiTexts.ThemeDark,
        _ => throw new InvalidOperationException(
            $"This screen has no name for the theme the application is drawn in: '{theme}'."),
    };

    private void ShowTheExport()
    {
        if (_lastExport is { } last)
        {
            var meetings = last.Meetings == 1
                ? UiTexts.OneMeeting.In(_language)
                : UiTexts.MeetingsCounted.In(_language, last.Meetings);

            LastExportText.Text = UiTexts.LastExport.In(
                _language,
                DisplayFormatter.Beside([DisplayFormatter.At(last.At), meetings, .. last.Kinds.Select(kind => Called(kind).In(_language))]),
                last.Folder);
            LastExportText.Visibility = Visibility.Visible;
        }
        else
        {
            LastExportText.Text = string.Empty;
            LastExportText.Visibility = Visibility.Collapsed;
        }

        foreach (var kind in Enum.GetValues<ExportKind>())
        {
            Ticks(kind).IsEnabled = !_exporting;
        }

        AutomationProperties.SetName(
            ExportButton, In(_exporting ? UiTexts.Exporting : UiTexts.ExportTheCorpusToAFolder));
        ToolTipService.SetToolTip(ExportButton, In(UiTexts.WhatAnExportIsFor));
        ExportButton.IsEnabled =
            Corpus().Refusal is null && ThereIsACorpus() && Ticked().Count > 0 && !_exporting;
    }

    private HashSet<ExportKind> Ticked() =>
        [.. Enum.GetValues<ExportKind>().Where(kind => Ticks(kind).IsChecked == true)];

    private CheckBox Ticks(ExportKind kind) => kind switch
    {
        ExportKind.Audio => ExportAudio,
        ExportKind.Transcripts => ExportTranscripts,
        ExportKind.Summaries => ExportSummaries,
        ExportKind.HandCorrections => ExportHandCorrections,
        _ => throw new InvalidOperationException(
            $"This screen has no tick for what an export takes: '{kind}'."),
    };

    private static UiText Called(ExportKind exported) => exported switch
    {
        ExportKind.Audio => UiTexts.ExportsAudio,
        ExportKind.Transcripts => UiTexts.ExportsTranscripts,
        ExportKind.Summaries => UiTexts.ExportsSummaries,
        ExportKind.HandCorrections => UiTexts.ExportsHandCorrections,
        _ => throw new InvalidOperationException(
            $"This screen has no words for what an export takes: '{exported}'."),
    };

    private void FillTheLanguagePicker()
    {
        _filling = true;
        try
        {
            LanguagePicker.ItemsSource = Languages.Select(offered => In(UiLanguages.Endonym(offered))).ToArray();
            LanguagePicker.SelectedIndex = Array.IndexOf(Languages, _language);
        }
        finally
        {
            _filling = false;
        }
    }

    private void SayWhereTheCorpusIs()
    {
        UiText? text = Corpus().Refusal switch
        {
            null => null,
            CorpusRefusal.SettingSaysNothingUsable => UiTexts.TheSettingSaysNothingUsable,
            CorpusRefusal.FolderDoesNotAnswer => UiTexts.TheCorpusFolderDidNotAnswer,
            CorpusRefusal.NoCorpusInTheFolder => UiTexts.ThereIsNoCorpusInThatFolder,
            CorpusRefusal.GoesWhenThePackageDoes => UiTexts.TheCorpusFolderGoesWhenThePackageDoes,
            _ => throw new InvalidOperationException(
                $"This screen has no text for corpus refusal '{Corpus().Refusal}'."),
        };

        CorpusText.Text = text is null ? Corpus().Path : text.In(_language, Corpus().Path);
    }

    private void ShowWhereClaudeCodeIs()
    {
        ClaudeCodeText.Text = ClaudeCodeService.WhereClaudeCodeIs()?.FullName ?? string.Empty;

        var sentence = _claudeCode switch
        {
            null => null,
            { Is: Availability.Answers } => _claudeCodeWasTested ? UiTexts.ClaudeCodeAnswers : null,
            { Is: Availability.NotOnThisMachine } => UiTexts.ClaudeCodeIsNotOnThisMachine,
            { Is: Availability.DoesNotAnswer } => UiTexts.ClaudeCodeDidNotAnswer,
            _ => throw new InvalidOperationException(
                $"This screen has no text for Claude Code availability '{_claudeCode.Is}'."),
        };

        ClaudeCodeStatusText.Text = sentence is null ? string.Empty : sentence.In(_language, _claudeCode?.Said);
        ClaudeCodeStatusText.Visibility = sentence is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task CheckClaudeCodeAsync(int ask)
    {
        var availability = await Task.Run(
                () => ClaudeCodeService.Provider().IsAvailableAsync(CancellationToken.None))
            .ConfigureAwait(true);

        if (_closed || !_open || ask != _claudeCodeAsk)
        {
            return;
        }

        _claudeCode = availability;
        ShowWhereClaudeCodeIs();
        Render();
    }

    private static bool? WhetherAKeyIsKept()
    {
        try
        {
            return DeepgramKeyService.IsThere;
        }
        catch (DeepgramKeyException)
        {
            return null;
        }
    }

    private void ShowTheKey()
    {
        var said = _aKeyIsKept switch
        {
            true => UiTexts.ADeepgramKeyIsKept,
            false => UiTexts.NoDeepgramKeyIsKept,
            null => UiTexts.WhetherADeepgramKeyIsKeptIsUnknown,
        };

        DeepgramKeyText.Text = said.In(_language);
        RemoveTheKeyButton.Visibility = _aKeyIsKept is false ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnDeepgramKeyTyped(object sender, RoutedEventArgs e) =>
        KeepTheKeyButton.IsEnabled = DeepgramKeyBox.Password.Length > 0;

    private void OnKeepTheKey(object sender, RoutedEventArgs e)
    {
        UiText? said = null;
        try
        {
            DeepgramKeyService.Keep(DeepgramKeyBox.Password);
        }
        catch (DeepgramKeyException refused)
        {
            said = Refused(refused.Refusal);
        }
        finally
        {
            DeepgramKeyBox.Password = string.Empty;
        }

        _aKeyIsKept = WhetherAKeyIsKept();
        ShowTheKey();

        if (said is null)
        {
            _status.Nothing();
            Render();
            return;
        }

        Say(said);
    }

    private void OnRemoveTheKey(object sender, RoutedEventArgs e)
    {
        try
        {
            DeepgramKeyService.Forget();
        }
        catch (DeepgramKeyException)
        {
        }

        _aKeyIsKept = WhetherAKeyIsKept();
        ShowTheKey();

        if (_aKeyIsKept is false)
        {
            _status.Nothing();
            Render();
            return;
        }

        Say(UiTexts.TheDeepgramKeyWasNotRemoved);
    }

    private static UiText Refused(DeepgramKeyRefusal refusal) => refusal switch
    {
        DeepgramKeyRefusal.NothingInIt => UiTexts.ThatIsNotADeepgramKey,
        DeepgramKeyRefusal.NotKept => UiTexts.ThisMachineWouldNotKeepTheKey,
        _ => throw new InvalidOperationException(
            $"Keeping a Deepgram key refused as '{refusal}', which only asking for one can say."),
    };

    public void GoBack()
    {
        if (_moving)
        {
            return;
        }

        Left?.Invoke(this, EventArgs.Empty);
    }

    private void OnStart(object sender, RoutedEventArgs e) => GoBack();

    private async void OnTestClaudeCode(object sender, RoutedEventArgs e)
    {
        _claudeCodeWasTested = true;
        await CheckClaudeCodeAsync(++_claudeCodeAsk);
    }

    private async void OnChangeWhereItIsKept(object sender, RoutedEventArgs e)
    {
        if (_choosingAFolder || _moving)
        {
            return;
        }

        _choosingAFolder = true;
        ChangeWhereItIsKept.IsEnabled = false;

        try
        {
            DirectoryInfo folder;

            try
            {
                var picker = new FolderPicker(_window);
                var picked = await picker.PickSingleFolderAsync();

                if (picked is null)
                {
                    return;
                }

                folder = new DirectoryInfo(picked.Path);
            }
            catch (Exception failedToOpen) when (failedToOpen is not OutOfMemoryException)
            {
                if (!_closed)
                {
                    Say(UiTexts.TheFolderPickerDidNotOpen);
                }

                return;
            }

            var inspected = CorpusLocation.Inspect(folder);

            if (inspected.Refusal is { } refusal)
            {
                if (!_closed)
                {
                    if (refusal == CorpusRefusal.NoCorpusInTheFolder && ThereAreMeetingsToMoveInto(folder))
                    {
                        OfferTheMove(folder);
                    }
                    else
                    {
                        Say(RefusalOfAPickedFolder(refusal), inspected.Path);
                    }
                }

                return;
            }

            try
            {
                await Task.Run(() => App.Home.Corpus.Choose(folder));
            }
            catch (Exception refused) when (ScreenFailures.Reportable(refused))
            {
                if (!_closed)
                {
                    Say(UiTexts.ThatDidNotGoThrough, refused.Message);
                }

                return;
            }

            if (_closed)
            {
                return;
            }

            CorpusChosen?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _choosingAFolder = false;

            if (!_closed)
            {
                ChangeWhereItIsKept.IsEnabled = true;
            }
        }
    }

    private bool ThereAreMeetingsToMoveInto(DirectoryInfo folder)
    {
        if (Corpus().Folder is not { } current || !CorpusDatabase.HoldsACorpus(current))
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

    private void OfferTheMove(DirectoryInfo folder)
    {
        _offeredMoveTo = folder;
        _status.Nothing();
        Render();

        MoveText.Text = UiTexts.TheMeetingsMoveTo.In(_language, folder.FullName);
        RemoveTheOldCopyTick.IsChecked = false;
        MovePanel.Visibility = Visibility.Visible;
    }

    private void StopOfferingTheMove()
    {
        _offeredMoveTo = null;
        MovePanel.Visibility = Visibility.Collapsed;
    }

    private void OnCancelTheMove(object sender, RoutedEventArgs e) => StopOfferingTheMove();

    private async void OnMoveTheMeetings(object sender, RoutedEventArgs e)
    {
        if (_moving || _offeredMoveTo is not { } to || Corpus().Folder is not { } from)
        {
            return;
        }

        if (ARecordingIsUnderWay)
        {
            Say(UiTexts.AMeetingIsBeingRecorded);
            return;
        }

        var removeTheOldCopy = RemoveTheOldCopyTick.IsChecked == true;
        var stopping = _movingStops.Token;
        Action? carryOn = null;
        var moved = false;

        Moving(true);

        try
        {
            if (StopTheRunner is { } stop)
            {
                carryOn = await stop();
            }

            await Task.Run(
                () => CorpusMove.Copy(from, to, stopping, whenWhole: () => App.Home.Corpus.Choose(to)),
                stopping);

            moved = true;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return;
        }
        catch (CorpusMoveRefused refused)
        {
            Moving(false);
            Say(RefusalOfAMove(refused.Refusal));
        }
        catch (Exception failed) when (ScreenFailures.Reportable(failed))
        {
            Moving(false);
            Say(UiTexts.TheMeetingsCouldNotBeMoved, failed.Message);
        }

        if (!moved)
        {
            carryOn?.Invoke();
            return;
        }

        Moving(false);

        if (_closed)
        {
            return;
        }

        StopOfferingTheMove();
        MeetingsMoved?.Invoke(this, new MeetingsMoved(from, to, removeTheOldCopy));
    }

    private void Moving(bool value)
    {
        if (_moving == value)
        {
            return;
        }

        _moving = value;

        if (_closed)
        {
            return;
        }

        IsEnabled = !value;

        if (value)
        {
            Say(UiTexts.Moving);
        }
        else
        {
            _status.Nothing();
            Render();
        }

        MayGoBackChanged?.Invoke(this, EventArgs.Empty);
    }

    private static UiText RefusalOfAMove(CorpusMoveRefusal refusal) => refusal switch
    {
        CorpusMoveRefusal.NotEmpty => UiTexts.TheFolderIsNotEmpty,
        CorpusMoveRefusal.GoesWhenThePackageDoes => UiTexts.ThatFolderGoesOnUninstall,
        CorpusMoveRefusal.InsideTheOther => UiTexts.OneFolderIsInsideTheOther,
        CorpusMoveRefusal.WorkPending => UiTexts.WorkMustFinishFirst,
        CorpusMoveRefusal.ARecordingWaits => UiTexts.ARecordingIsWaitingToBeDecided,
        _ => throw new InvalidOperationException(
            $"This screen has no text for corpus move refusal '{refusal}'."),
    };

    private async void OnChangeWhereClaudeCodeIs(object sender, RoutedEventArgs e)
    {
        if (_choosingClaudeCode)
        {
            return;
        }

        _choosingClaudeCode = true;
        ChangeWhereClaudeCodeIs.IsEnabled = false;

        try
        {
            FileInfo executable;

            try
            {
                var picker = new FileOpenPicker(_window);
                picker.FileTypeFilter.Add(".exe");
                picker.FileTypeFilter.Add(".cmd");

                var picked = await picker.PickSingleFileAsync();

                if (picked is null)
                {
                    return;
                }

                executable = new FileInfo(picked.Path);
            }
            catch (Exception failedToOpen) when (failedToOpen is not OutOfMemoryException)
            {
                if (!_closed)
                {
                    Say(UiTexts.TheFilePickerDidNotOpen);
                }

                return;
            }

            try
            {
                await Task.Run(() => App.Home.ClaudeCode.Choose(executable));
            }
            catch (Exception refused) when (ScreenFailures.Reportable(refused))
            {
                if (!_closed)
                {
                    Say(UiTexts.ThatDidNotGoThrough, refused.Message);
                }

                return;
            }

            if (_closed)
            {
                return;
            }

            _status.Nothing();
            _claudeCode = null;
            _claudeCodeWasTested = false;
            ShowWhereClaudeCodeIs();
            Render();

            await CheckClaudeCodeAsync(++_claudeCodeAsk);
        }
        finally
        {
            _choosingClaudeCode = false;

            if (!_closed)
            {
                ChangeWhereClaudeCodeIs.IsEnabled = true;
            }
        }
    }

    private static UiText RefusalOfAPickedFolder(CorpusRefusal refusal) => refusal switch
    {
        CorpusRefusal.SettingSaysNothingUsable => UiTexts.TheSettingSaysNothingUsable,
        CorpusRefusal.FolderDoesNotAnswer => UiTexts.TheCorpusFolderDidNotAnswer,
        CorpusRefusal.NoCorpusInTheFolder => UiTexts.ThereIsNoCorpusInThatFolder,
        CorpusRefusal.GoesWhenThePackageDoes => UiTexts.TheCorpusFolderGoesWhenThePackageDoes,
        _ => throw new InvalidOperationException(
            $"This screen has no text for corpus refusal '{refusal}' from a picked folder."),
    };

    private void OnExportTicked(object sender, RoutedEventArgs e)
    {
        if (_corpus is null)
        {
            return;
        }

        ShowTheExport();
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var kinds = Ticked();
        if (_exporting
            || _choosingAFolder
            || kinds.Count == 0
            || Corpus().Refusal is not null
            || Corpus().Folder is not { } folder
            || !ThereIsACorpus())
        {
            return;
        }

        DirectoryInfo chosen;
        _choosingAFolder = true;

        try
        {
            var picker = new FolderPicker(_window);
            var picked = await picker.PickSingleFolderAsync();

            if (picked is null)
            {
                return;
            }

            chosen = new DirectoryInfo(picked.Path);
        }
        catch (Exception failedToOpen) when (failedToOpen is not OutOfMemoryException)
        {
            if (!_closed)
            {
                Say(UiTexts.TheFolderPickerDidNotOpen);
            }

            return;
        }
        finally
        {
            _choosingAFolder = false;
        }

        if (_closed)
        {
            return;
        }

        var at = Now();
        _exporting = true;
        ShowTheExport();

        CorpusExported exported;

        try
        {
            CorpusExported? made = null;
            await _writes.Run(async () => made = await Task.Run(() =>
            {
                using var context = CorpusDatabase.OpenMigrated(folder);
                return CorpusExport.Into(context, chosen.FullName, kinds, TimeZoneInfo.Local, at);
            }));
            exported = made!;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Say(UiTexts.ThatDidNotGoThrough, refused.Message);
            }

            return;
        }
        finally
        {
            _exporting = false;

            if (!_closed)
            {
                ShowTheExport();
            }
        }

        if (_closed)
        {
            return;
        }

        _lastExport = new LastExport(at, [.. kinds.Order()], exported.Meetings, exported.Folder.FullName);
        _status.Nothing();
        ShowTheExport();

        if (exported.LeftOut.Count == 0)
        {
            Render();
            return;
        }

        var index = Path.Combine(exported.Folder.FullName, CorpusExport.IndexName);
        if (exported.LeftOut.Count == 1)
        {
            Say(UiTexts.OneFileWasNotThere, index);
        }
        else
        {
            Say(UiTexts.SomeFilesWereNotThere, exported.LeftOut.Count, index);
        }
    }

    private async void OnAfterARecordingChosen(object sender, RoutedEventArgs e)
    {
        if (_filling
            || !_settledIsKnown
            || Chose(sender) is not { } chosen
            || chosen == _wantedAfterARecording
            || Corpus().Folder is not { } folder)
        {
            return;
        }

        var at = Now();
        var ask = _afterARecordingChoice.Ask();
        _wantedAfterARecording = chosen;
        var wrote = false;

        try
        {
            await _writes.Run(async () =>
            {
                if (!_afterARecordingChoice.IsStill(ask))
                {
                    return;
                }

                await Task.Run(() =>
                {
                    folder.Create();
                    using var context = CorpusDatabase.OpenMigrated(folder);
                    new CorpusSettings(context).WhenARecordingEnds(chosen, at);
                });

                wrote = true;
            });
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                if (_afterARecordingChoice.IsStill(ask))
                {
                    _wantedAfterARecording = _afterARecording;
                    ShowWhatHappensWhenARecordingEnds();
                }

                Say(UiTexts.ThatDidNotGoThrough, refused.Message);
            }

            return;
        }

        if (wrote)
        {
            _afterARecording = chosen;

            if (_afterARecordingChoice.IsStill(ask))
            {
                _wantedAfterARecording = chosen;
            }
        }

        if (_closed || !_afterARecordingChoice.IsStill(ask))
        {
            return;
        }

        _status.Nothing();
        ShowWhatHappensWhenARecordingEnds();

        SayWhereTheCorpusIs();
        Render();
    }

    private async void OnSummaryModelChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling
            || !_settledIsKnown
            || SummaryModelPicker.SelectedIndex < 0
            || Corpus().Folder is not { } folder)
        {
            return;
        }

        var chosen = Models[SummaryModelPicker.SelectedIndex];
        if (chosen == _wantedSummaryModel)
        {
            return;
        }

        var at = Now();
        var ask = _summaryModelChoice.Ask();
        _wantedSummaryModel = chosen;
        var wrote = false;

        try
        {
            await _writes.Run(async () =>
            {
                if (!_summaryModelChoice.IsStill(ask))
                {
                    return;
                }

                await Task.Run(() =>
                {
                    folder.Create();
                    using var context = CorpusDatabase.OpenMigrated(folder);
                    new CorpusSettings(context).SummaryModel(chosen, at);
                });

                wrote = true;
            });
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                if (_summaryModelChoice.IsStill(ask))
                {
                    _wantedSummaryModel = _summaryModel;
                    ShowWhatHappensWhenARecordingEnds();
                }

                Say(UiTexts.ThatDidNotGoThrough, refused.Message);
            }

            return;
        }

        if (wrote)
        {
            _summaryModel = chosen;

            if (_summaryModelChoice.IsStill(ask))
            {
                _wantedSummaryModel = chosen;
            }
        }

        if (_closed || !_summaryModelChoice.IsStill(ask))
        {
            return;
        }

        _status.Nothing();
        ShowWhatHappensWhenARecordingEnds();
        SayWhereTheCorpusIs();
        Render();
    }

    private async void OnSummaryEffortChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling
            || !_settledIsKnown
            || EffortPicker.SelectedIndex < 0
            || Corpus().Folder is not { } folder)
        {
            return;
        }

        var chosen = Efforts[EffortPicker.SelectedIndex];
        if (chosen == _wantedSummaryEffort)
        {
            return;
        }

        var at = Now();
        var ask = _summaryEffortChoice.Ask();
        _wantedSummaryEffort = chosen;
        var wrote = false;

        try
        {
            await _writes.Run(async () =>
            {
                if (!_summaryEffortChoice.IsStill(ask))
                {
                    return;
                }

                await Task.Run(() =>
                {
                    folder.Create();
                    using var context = CorpusDatabase.OpenMigrated(folder);
                    new CorpusSettings(context).SummaryEffort(chosen, at);
                });

                wrote = true;
            });
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                if (_summaryEffortChoice.IsStill(ask))
                {
                    _wantedSummaryEffort = _summaryEffort;
                    ShowWhatHappensWhenARecordingEnds();
                }

                Say(UiTexts.ThatDidNotGoThrough, refused.Message);
            }

            return;
        }

        if (wrote)
        {
            _summaryEffort = chosen;

            if (_summaryEffortChoice.IsStill(ask))
            {
                _wantedSummaryEffort = chosen;
            }
        }

        if (_closed || !_summaryEffortChoice.IsStill(ask))
        {
            return;
        }

        _status.Nothing();
        ShowWhatHappensWhenARecordingEnds();
        SayWhereTheCorpusIs();
        Render();
    }

    private RadioButton Offers(AfterARecording answer) => answer switch
    {
        AfterARecording.TranscribeAndSummarise => AfterTranscribeAndSummarise,
        AfterARecording.Transcribe => AfterTranscribe,
        AfterARecording.DoNothing => AfterNothing,
        _ => throw new InvalidOperationException(
            $"This screen has no option for what happens after a recording: '{answer}'."),
    };

    private AfterARecording? Chose(object sender) => Enum.GetValues<AfterARecording>()
        .Cast<AfterARecording?>()
        .FirstOrDefault(answer => ReferenceEquals(Offers(answer!.Value), sender));

    private void OnWhoIsUsingThisTyped(object sender, TextChangedEventArgs e) => ShowWhoIsUsingThis();

    private async void OnKeepWhoIsUsingThis(object sender, RoutedEventArgs e)
    {
        if (!WhoIsUsingThis().MayBeKept || Corpus().Folder is not { } folder)
        {
            return;
        }

        var name = WhoIsUsingThis().Name;
        _whoIsUsingThis = _whoIsUsingThis with { BeingKept = true };
        ShowWhoIsUsingThis();

        try
        {
            await _writes.Run(() => Task.Run(() =>
            {
                folder.Create();
                using var context = CorpusDatabase.OpenMigrated(folder);
                new HumanLayer(context, TimeProvider.System).ThisIsMe(name);
            }));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Say(UiTexts.WhoIsUsingThisWasNotKept);
            }

            return;
        }
        finally
        {
            _whoIsUsingThis = _whoIsUsingThis with { BeingKept = false };

            if (!_closed)
            {
                ShowWhoIsUsingThis();
            }
        }

        if (_closed)
        {
            return;
        }

        _whoIsUsingThis = _whoIsUsingThis with { SomebodyHasSaid = true };
        WhoIsUsingThisBox.Text = name;

        SayWhereTheCorpusIs();
        Say(UiTexts.WhoIsUsingThisIsKept, name);
    }

    private void OnLanguageChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || LanguagePicker.SelectedIndex < 0)
        {
            return;
        }

        var chosen = Languages[LanguagePicker.SelectedIndex];

        if (chosen == _language)
        {
            return;
        }

        LanguageChosen?.Invoke(this, chosen);
    }

    private void OnThemeChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ThemePicker.SelectedIndex < 0)
        {
            return;
        }

        var chosen = Themes[ThemePicker.SelectedIndex];
        if (chosen == _theme)
        {
            return;
        }

        _theme = chosen;
        ThemeHelper.Apply(XamlRoot?.Content, AppWindow.GetFromWindowId(_window), chosen);

        try
        {
            ThemeChoice.OfThisUser().Write(chosen);
            _status.Nothing();
            Render();
        }
        catch (Exception unwritable) when (ScreenFailures.Reportable(unwritable))
        {
            Say(UiTexts.TheThemeWasNotRemembered);
        }
    }

    private static UtcTimestamp Now() => UtcTimestamp.From(TimeProvider.System.GetUtcNow());

    private void Say(UiText text, params object?[] values)
    {
        _status.Says(text, values);
        Render();
    }

    private void Render()
    {
        StatusText.Text = _status.In(_language);
        StatusText.Visibility = _status.IsSaying ? Visibility.Visible : Visibility.Collapsed;
    }
}

public sealed record MeetingsMoved(DirectoryInfo From, DirectoryInfo To, bool RemoveTheOld);
