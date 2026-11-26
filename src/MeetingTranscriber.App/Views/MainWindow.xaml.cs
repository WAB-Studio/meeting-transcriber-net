using System.Globalization;

using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.EntityFrameworkCore;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Duration = MeetingTranscriber.Domain.Time.Duration;

namespace MeetingTranscriber.App.Views;

public sealed partial class MainWindow : Window
{
    private static readonly (UiText Name, string Tag)[] Spoken =
    [
        (UiTexts.SpanishName, "es"),
        (UiTexts.EnglishName, "en"),
    ];

    private readonly CorpusFolder _corpus;

    private readonly List<TextLine> _report = [];

    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };

    private readonly DispatcherTimer _meters = new() { Interval = TimeSpan.FromMilliseconds(50) };

    private UiLanguage _language;
    private readonly ScreenStatus _status = new();

    private readonly AddPersonDialog _askingWhoTheyAre = new();

    private bool _filling;

    private readonly DeviceChanges? _devices;

    private readonly DispatcherQueue _drawnOn;

    private AudioDevice[] _microphones;

    private int _lookQueued;

    private OfferedProgram[] _offered = [];

    private RecorderSource[] _sources = [RecorderSource.TheWholeMachine];

    private bool _aSubScreenHadTheRoom;

    private CorpusDbContext? _context;
    private MeetingRecording? _recording;

    private RecorderStep _step = RecorderStep.Nothing;

    private SavingWork? _saving;

    private bool _closed;

    private bool _nothingCame;

    private bool _wentAway;

    private bool _taken;

    private bool _openingAnotherProgram;

    private bool _changingTheMicrophone;

    private (AudioDevice? Microphone, RecorderSource? Source)? _listeningTo;

    private ListeningBeforeAMeeting? _listening;

    private Task _listeningWork = Task.CompletedTask;

    private int _listeningAsked;

    private string _lastRefusedToListen = string.Empty;

    private bool _windowIsActive = true;

    private bool _openingTheMicrophoneAgain;

    private IReadOnlyList<ChannelReading> _channels = [];

    private readonly MeterWords _words = new();

    private RecorderChoices _chosen = RecorderChoices.Nothing;

    private readonly SourcesChosenLastTime _sourcesKept = SourcesChosenLastTime.OfThisUser();

    private bool _toldTheSourcesWereNotKept;

    public MainWindow(UiLanguage language, CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        _language = language;
        _corpus = corpus;

        InitializeComponent();

        _watch.Tick += OnWatch;
        _meters.Tick += OnMeters;
        _drawnOn = DispatcherQueue;
        Closed += OnClosed;

        ExtendTheBarIntoTheTitleBar();

        TheOthers.Identity = "SourcePicker";
        Mine.Identity = "MicrophonePicker";

        TheOthers.StyleWantingAnAnswer = WantingAnAnswer();
        Mine.StyleWantingAnAnswer = WantingAnAnswer();

        Meetings.ViewModel.Start();
        Meetings.ViewModel.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(MeetingListViewModel.IsExpanded))
            {
                Refresh();
            }
        };

        var messenger = App.GetService<IMessenger>();
        messenger.Register<MainWindow, MeetingLeft>(this, (window, _) => window.OnLeftTheMeeting());
        messenger.Register<MainWindow, ClassificationRequest>(this, (window, asked) => window.OnClassifyTheMeeting(asked.Meeting));
        messenger.Register<MainWindow, SpeakerNamesRequest>(this, (window, asked) => window.OnNameTheVoices(asked.Meeting));
        messenger.Register<MainWindow, NodeOpenRequest>(this, (window, asked) => window.OnNodeChosen(asked.Node));
        messenger.Register<MainWindow, ConfirmationRequest>(this, (window, asked) => asked.Reply(window.ConfirmAsync(asked)));
        messenger.Register<MainWindow, MeetingOpenRequest>(this, (window, asked) => window.OnMeetingChosenFromANode(asked.Meeting));
        messenger.Register<MainWindow, VoicesNamed>(this, (window, _) => window.OnVoicesNamed());
        messenger.Register<MainWindow, VoicesLeft>(this, (window, _) => window.LeaveTheVoices());
        messenger.Register<MainWindow, CorrectionRequest>(this, (window, asked) => window.OnCorrectWords(asked));
        messenger.Register<MainWindow, MayGoBackChanged>(this, (window, _) => window.BackButton.IsEnabled = window.TheRoomMayBeLeft());

        messenger.Register<MainWindow, MeetingFiled>(this, (window, filed) => window.OnFiled(filed.Meeting));
        messenger.Register<MainWindow, ClassificationLeft>(this, (window, _) => window.Refresh());
        messenger.Register<MainWindow, WhoIsThisRequest>(this, (window, asked) =>
            asked.Reply(window._askingWhoTheyAre.AskAsync(window.Content.XamlRoot, asked.OpenedOver, asked.Organizations, asked.Correcting)));

        messenger.Register<MainWindow, SettingsLeft>(this, (window, _) => window.OnLeftTheSettings());
        messenger.Register<MainWindow, ThemeChosen>(this, (window, chosen) => ThemeHelper.Apply(window, chosen.Theme));

        Settings.ViewModel.Open(AppWindow.Id);

        Refresh();

        var microphones = Ask(AudioDevices.Microphones, UiTexts.WindowsDidNotSayWhatMicrophonesThereAre);
        _microphones = [.. microphones ?? []];
        ReadThePrograms();

        _chosen = RecorderChoices.AsLastChosen(_sourcesKept.Read(), _microphones, _offered)
            .WithTheDefaults(_microphones);
        OfferTheLastLanguageAgain();

        if (microphones is { Count: 0 })
        {
            Say(UiTexts.NoMicrophoneOnThisMachine);
        }

        var back = new KeyboardAccelerator
        {
            Key = Windows.System.VirtualKey.Left,
            Modifiers = Windows.System.VirtualKeyModifiers.Menu,
        };
        back.Invoked += OnBackAccelerated;
        Content.KeyboardAccelerators.Add(back);

        Content.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Activated += OnActivated;

        ReadIn(language);

        _devices = Ask(DeviceChanges.Listening, UiTexts.WindowsWillNotSayWhenTheDevicesChange);

        if (_devices is not null)
        {
            _devices.Changed += OnTheDevicesChanged;
        }
    }

    private void ExtendTheBarIntoTheTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        TheBarMoved();
        TheApplication.Loaded += (_, _) =>
        {
            TheBarMoved();
            Content.XamlRoot.Changed += (_, _) => TheBarMoved();
        };
        TheApplication.SizeChanged += (_, _) => TheBarMoved();
        TheApplication.LayoutUpdated += (_, _) => TheBarMoved();
        AppWindow.Changed += (_, change) =>
        {
            if (change.DidSizeChange)
            {
                _drawnOn.TryEnqueue(TheBarMoved);
            }
        };
    }

    private void TheBarMoved() => App.Crashes.Guard(nameof(TheBarMoved), () =>
    {
        if (_closed)
        {
            return;
        }

        var scale = Content?.XamlRoot?.RasterizationScale ?? 1;

        if (CaptionStrip.ReservedWidth(AppWindow.TitleBar.RightInset, scale) is not { } inset)
        {
            return;
        }

        CaptionSpace.Width = new GridLength(inset);
        HandOverTheCaption(scale, inset);
    });

    private void HandOverTheCaption(double scale, double inset)
    {
        if (Content is not FrameworkElement root || TheApplication.ActualHeight <= 0)
        {
            return;
        }

        var bar = TheApplication.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        (double Left, double Right)? back = null;

        if (BackButton.Visibility == Visibility.Visible && BackButton.ActualWidth > 0)
        {
            var at = BackButton.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            back = (at.X, at.X + BackButton.ActualWidth);
        }

        var rects = CaptionStrip.For(scale, root.ActualWidth, bar.Y + TheApplication.ActualHeight, back, inset);

        if (rects.SequenceEqual(_caption))
        {
            return;
        }

        _caption = rects;
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(
            NonClientRegionKind.Caption,
            [.. rects.Select(r => new Windows.Graphics.RectInt32(r.X, r.Y, r.Width, r.Height))]);
    }

    private IReadOnlyList<PixelRect> _caption = [];

    public event EventHandler? PackagingChecksAsked;

    public Func<Task<Action>>? StopTheRunner
    {
        get => Settings.ViewModel.StopTheRunner;
        set => Settings.ViewModel.StopTheRunner = value;
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();
        Title = UiTexts.TheApplicationsName.In(language);

        FillThePickers();
        Render();
        Refresh();

        Meetings.ReadIn();
        Reading.ReadIn();
        NodeStory.ReadIn();
        Classifying.ReadIn();
        Voices.ReadIn();
        Corrections.ReadIn();
        Settings.ReadIn();
        Refresh();
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    public void Report(UiText text, params object?[] values) => Say(text, values);

    private RecorderScreen Screen()
    {
        var state = RecorderStates.Of(
            corpus: _corpus.Refusal is null,
            started: _recording is not null,
            paused: _recording?.IsPaused ?? false,
            step: _step);

        return new RecorderScreen
        {
            State = state,
            Chosen = _chosen,
            NothingCameFromTheProgram = _nothingCame,
            TheProgramWentAway = _wentAway,
            WholeMachineTaken = _taken,
            AnotherProgramIsBeingOpened = _openingAnotherProgram,
            TheMicrophoneIsBeingChanged = _changingTheMicrophone,

            TheMicrophoneDied = Meters(state).TheMicrophoneDied,
            TheMicrophoneIsBeingOpenedAgain = _openingTheMicrophoneAgain,

            TheRoomBelowHasTheWindow = Meetings.ViewModel.IsExpanded || TheSubScreenWithTheRoom() is not null,
        };
    }

    private readonly record struct SubScreen(
        FrameworkElement Screen, bool HasTheRoom, Action GoBack, bool MayBeLeft = true);

    private SubScreen[] TheSubScreens() =>
    [
        new(Settings, Settings.ViewModel.IsOpen, Settings.ViewModel.GoBack, Settings.ViewModel.MayGoBack),
        new(Classifying, Classifying.ViewModel.IsOpen, Classifying.ViewModel.GoBack),
        new(Corrections, Corrections.ViewModel.IsOpen, LeaveTheCorrections, Corrections.ViewModel.MayGoBack),
        new(Voices, Voices.ViewModel.IsOpen, LeaveTheVoices),
        new(NodeStory, NodeStory.ViewModel.IsOpen, LeaveTheNode),
        new(Reading, Reading.ViewModel.IsOpen, Reading.ViewModel.GoBack),
    ];

    private FrameworkElement? TheSubScreenWithTheRoom() =>
        TheSubScreens().FirstOrDefault(sub => sub.HasTheRoom).Screen;

    private RecordingMeters Meters(RecorderState state) => MetersOf(state, _channels);

    private static RecordingMeters MetersOf(RecorderState state, IReadOnlyList<ChannelReading> readings) =>
        state == RecorderState.Choosing
            ? RecordingMeters.BeforeAMeeting(readings)
            : RecordingMeters.Of(state, readings);

    private void Refresh()
    {
        var screen = Screen();

        Settings.ViewModel.ARecordingIsUnderWay = screen.State is RecorderState.Starting
            or RecorderState.Recording or RecorderState.Paused or RecorderState.Finishing;

        RecordButton.IsEnabled = screen.Allows(RecorderPress.Start);
        ShowThePausePress(screen);
        NameTheStopPresses();
        StopButton.IsEnabled = screen.Allows(RecorderPress.Stop);

        var wholeMachine = screen.Allows(RecorderPress.RecordTheWholeMachine);
        var anotherProgram = screen.Allows(RecorderPress.ChooseAnotherProgram);
        WaysOutOfTheSilence.Visibility = wholeMachine || anotherProgram
            ? Visibility.Visible
            : Visibility.Collapsed;
        ChangeTheProgramButton.Visibility = anotherProgram ? Visibility.Visible : Visibility.Collapsed;
        WholeMachineButton.Visibility = wholeMachine ? Visibility.Visible : Visibility.Collapsed;

        var saving = screen.State == RecorderState.Finishing;
        TheNextMeeting.Visibility = saving ? Visibility.Collapsed : Visibility.Visible;
        SavingCard.Visibility = saving ? Visibility.Visible : Visibility.Collapsed;
        ShowTheSteps();

        var choosing = screen.State == RecorderState.Choosing;
        Mine.PickerIsLive = choosing || screen.Allows(RecorderPress.ChangeTheMicrophone);
        TheOthers.PickerIsLive = choosing || screen.Allows(RecorderPress.ChangeTheSource);
        SpokenPicker.IsEnabled = choosing;

        var unanswered = screen.Unanswered;
        TheOthers.WantsAnAnswer = unanswered.Contains(RecorderQuestion.Source);
        Mine.WantsAnAnswer = unanswered.Contains(RecorderQuestion.Microphone);
        SpokenPicker.Style = unanswered.Contains(RecorderQuestion.Spoken)
            ? WantingAnAnswer()
            : (Style)Application.Current.Resources["DropDown"];

        var clock = ClockAt(screen.State);

        ShowTheClock(clock);
        ShowTheStrip(screen, clock);
        ShowTheMeters(screen);

        ShowWhatTheRoomIsShowing(screen);

        Announce(screen.State);

        ListenAsTheScreenAsks(screen);
    }

    private RecordingClock ClockAt(RecorderState state)
    {
        var now = Now();

        return RecordingClock.Of(
            state, _recording?.Card.StartedAt, now, _recording?.PausedFor(now) ?? Duration.Zero);
    }

    private void ShowThePausePress(RecorderScreen screen)
    {
        var paused = screen.State == RecorderState.Paused;
        var says = paused ? UiTexts.Resume : UiTexts.Pause;

        PauseButton.IsEnabled = screen.Allows(RecorderPress.Pause) || screen.Allows(RecorderPress.Resume);
        PauseGlyph.Glyph = paused ? "\uE768" : "\uE769";
        AutomationProperties.SetName(PauseButton, In(says));
        ToolTipService.SetToolTip(PauseButton, In(says));
    }

    private void NameTheStopPresses()
    {
        foreach (var press in new[] { StopButton, StripStopButton })
        {
            AutomationProperties.SetName(press, In(UiTexts.Stop));
            ToolTipService.SetToolTip(press, In(UiTexts.Stop));
        }
    }

    private Style WantingAnAnswer() => (Style)((FrameworkElement)Content).Resources["DropDownWantingAnAnswer"];

    private void ShowTheClock(RecordingClock clock)
    {
        TheClock.Visibility = clock.Showing ? Visibility.Visible : Visibility.Collapsed;

        TheClock.Text = clock.Showing ? DisplayFormatter.Long(clock.Ran) : string.Empty;
    }

    private void ShowTheStrip(RecorderScreen screen, RecordingClock clock)
    {
        StripStopButton.IsEnabled = screen.Allows(RecorderPress.Stop);

        if (!screen.TheStripIsOnScreen)
        {
            return;
        }

        StripSays.Text = In(WhatTheMeetingIsDoing(screen.State));

        var line = clock.Showing
            ? DisplayFormatter.Beside(DisplayFormatter.Long(clock.Ran), Following(screen.Chosen))
            : Following(screen.Chosen);

        StripLine.Text = line;
    }

    private string Following(RecorderChoices chosen) =>
        DisplayFormatter.Beside(Capturing(chosen.Source!.Follow?.Name), chosen.Microphone!.Name);

    private static UiText WhatTheMeetingIsDoing(RecorderState state) => state switch
    {
        RecorderState.Starting => UiTexts.TheDevicesAreOpening,
        RecorderState.Recording => UiTexts.TheMeetingIsBeingRecorded,
        RecorderState.Paused => UiTexts.TheMeetingIsPaused,
        RecorderState.Finishing => UiTexts.TheMeetingIsBeingSaved,
        _ => throw new InvalidOperationException(
            $"The strip has no word for recorder state '{state}'."),
    };

    private void ReadTheDevices()
    {
        if (_recording is { } recording)
        {
            _channels = ChannelReading.ReadFrom(recording);
        }
        else if (_listening is { } listening)
        {
            _channels = ChannelReading.ReadFrom(listening);
        }
        else
        {
            return;
        }

        _words.Take(_channels, Environment.TickCount64);
    }

    private void ShowTheMeters(RecorderScreen screen)
    {
        var meters = Meters(screen.State);

        var others = meters.On(AudioChannel.Loopback);
        var mine = meters.On(AudioChannel.Microphone);

        var worded = MetersOf(screen.State, _words.Said);

        Show(others, worded.On(AudioChannel.Loopback), TheOthers, screen.TheNoticeIsOnScreen);
        Show(mine, worded.On(AudioChannel.Microphone), Mine, noSignal: false);

        Tell(
            OthersSentNothing,
            screen.TheNoticeIsOnScreen,
            screen.TheProgramWentAwayIsOnScreen
                ? UiTexts.ThatProgramWentAway
                : UiTexts.NothingCameFromThatProgram,
            Capturing(_recording?.FollowingNow?.Name));

        Tell(
            OthersStopped,
            others?.Stopped ?? false,
            UiTexts.TheOthersChannelStoppedOnItsOwn,
            Capturing(others?.Capturing),
            CutAt(others));
        Tell(
            MineStopped,
            mine?.Stopped ?? false,
            UiTexts.TheMicrophoneChannelStoppedOnItsOwn,
            Capturing(mine?.Capturing),
            CutAt(mine));

        Tell(
            OthersMoved,
            others?.Moved ?? false,
            UiTexts.TheChannelMovedToAnotherDevice,
            Capturing(others?.WasCapturing),
            Capturing(others?.Capturing));
        Tell(
            MineMoved,
            mine?.Moved ?? false,
            UiTexts.TheChannelMovedToAnotherDevice,
            Capturing(mine?.WasCapturing),
            Capturing(mine?.Capturing));

        MineTryAgainButton.Visibility = screen.Allows(RecorderPress.TryTheMicrophoneAgain)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private static string? CutAt(ChannelReading? reading) =>
        reading?.StoppedAt is { } moment ? DisplayFormatter.TimeOfDay(moment) : null;

    private void Show(ChannelReading? reading, ChannelReading? worded, ChannelStrip strip, bool noSignal)
    {
        if (reading is null)
        {
            strip.LoudnessSaid = string.Empty;
            strip.LoudestSoFarSaid = string.Empty;
            strip.Show(null, noSignal: false);
            return;
        }

        if (reading.Stopped)
        {
            strip.LoudnessSaid = UiTexts.ItWasCutOffAt.In(_language, CutAt(reading));

            strip.LoudestSoFarSaid = string.Empty;
            strip.Show(reading, noSignal: false);
            return;
        }

        if (noSignal)
        {
            strip.LoudnessSaid = In(UiTexts.NoSignal);
            strip.LoudestSoFarSaid = string.Empty;
            strip.Show(reading, noSignal: true);
            return;
        }

        strip.LoudnessSaid = (worded ?? reading).Loudness ?? In(UiTexts.NothingIsArriving);

        strip.LoudestSoFarSaid = strip.Show(reading, noSignal: false) is { } loudest
            ? UiTexts.TheLoudestSoFar.In(_language, loudest.ToString("0.0", CultureInfo.InvariantCulture))
            : string.Empty;
    }

    private void NameTheChannels()
    {
        TheOthers.Describe(In(UiTexts.TheOthersRole), In(UiTexts.WhatToRecordFromThisMachine));

        Mine.Describe(In(UiTexts.MyRole), In(UiTexts.Microphone));
    }

    private static double Sized(string key) => (double)Application.Current.Resources[key];

    private string Capturing(string? capturing) => capturing ?? In(UiTexts.EverythingThisMachinePlays);

    private void Tell(TextBlock line, bool showing, UiText says, params object?[] values)
    {
        ArgumentNullException.ThrowIfNull(says);

        var said = values.Length == 0 ? In(says) : says.In(_language, values);
        var words = showing ? said : string.Empty;

        if (line.Text == words)
        {
            return;
        }

        if (!showing)
        {
            line.Text = words;
            line.Visibility = Visibility.Collapsed;
            return;
        }

        line.Visibility = Visibility.Visible;
        line.UpdateLayout();
        line.Text = words;

        FrameworkElementAutomationPeer
            .FromElement(line)?
            .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Announce(RecorderState state)
    {
        switch (state)
        {
            case RecorderState.WithoutACorpus:
                Status(UiTexts.ChangeWhereTheCorpusIsFromSettings);
                break;
            case RecorderState.Choosing:
                Hush();
                break;
            case RecorderState.Recording:
                Hush();
                break;
            case RecorderState.Paused:
                Hush();
                break;
            case RecorderState.Starting:
                Hush();
                break;
            case RecorderState.Finishing:
                Hush();
                break;
            default:
                throw new InvalidOperationException(
                    $"This screen has no line for recorder state '{state}'.");
        }
    }

    private void ShowTheSave(SavingWork underway)
    {
        if (_closed || _step != RecorderStep.Finishing)
        {
            return;
        }

        _saving = underway;
        ShowTheSteps();
    }

    private void ShowTheSteps()
    {
        SavingSteps.Children.Clear();

        if (_saving is not { } underway)
        {
            return;
        }

        foreach (var step in SavingTheMeeting.Steps)
        {
            var standing = SavingTheMeeting.StandingOf(step, underway);
            var line = Step(step, standing);

            SavingSteps.Children.Add(line);

            if (standing == StepStanding.Underway)
            {
                Saying(line, In(Words(step)));
            }
        }
    }

    private UIElement Step(SavingWork step, StepStanding standing)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

        line.Children.Add(Mark(standing));
        line.Children.Add(new TextBlock
        {
            Text = In(Words(step)),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,

            Opacity = standing == StepStanding.Underway ? 1 : 0.65,
        });

        return line;
    }

    private static void Saying(UIElement line, string words)
    {
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(line, words);

        FrameworkElementAutomationPeer
            .CreatePeerForElement(line)
            .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private FrameworkElement Mark(StepStanding standing)
    {
        var (mark, said) = standing switch
        {
            StepStanding.Done => ((FrameworkElement)new FontIcon { Glyph = "", FontSize = Sized("BodySize") },
                (UiText?)UiTexts.ThisStepIsDone),
            StepStanding.Underway => (new ProgressRing { IsActive = true }, UiTexts.ThisStepIsUnderWay),
            StepStanding.NotYet => (new Border(), null),
            _ => throw new InvalidOperationException(
                $"This screen has no mark for step standing '{standing}'."),
        };

        mark.Width = 16;
        mark.Height = 16;
        mark.VerticalAlignment = VerticalAlignment.Center;

        if (said is not null)
        {
            AutomationProperties.SetName(mark, In(said));
        }

        return mark;
    }

    private static UiText Words(SavingWork step) => step switch
    {
        SavingWork.LettingTheSourcesGo => UiTexts.LettingBothSourcesGo,
        SavingWork.WritingTheMeetingDown => UiTexts.SavingTheAudioOfBothChannels,
        _ => throw new InvalidOperationException(
            $"This screen has no words for saving step '{step}'."),
    };

    private MeetingRecording TheMeetingBeingRecorded() =>
        _recording ?? throw new InvalidOperationException(
            "The screen reads as recording with no meeting under it.");

    private void FillThePickers()
    {
        NameTheChannels();
        FillTheMicrophones();
        FillTheSources();
        FillTheSpoken();
    }

    private void FillTheMicrophones() =>
        Mine.Offer(
            [.. _microphones.Select(device => DeviceLines.Of(device.Name, device.IsDefault).In(_language))],
            _chosen.Microphone is null
                ? -1
                : Array.FindIndex(_microphones, device =>
                    device.Id.Equals(_chosen.Microphone.Id, StringComparison.OrdinalIgnoreCase)));

    private void FillTheSources() =>
        TheOthers.Offer(
            [.. _sources.Select(NameOf)],
            _chosen.Source is null ? -1 : Array.IndexOf(_sources, _chosen.Source));

    private void FillTheSpoken()
    {
        _filling = true;
        try
        {
            SpokenPicker.ItemsSource = Spoken.Select(offered => In(offered.Name)).ToArray();
            SpokenPicker.SelectedIndex = _chosen.Spoken is null
                ? -1
                : Array.FindIndex(Spoken, offered => offered.Tag == _chosen.Spoken);
        }
        finally
        {
            _filling = false;
        }
    }

    private void ReadThePrograms()
    {
        if (Ask(AudioPrograms.Offered, UiTexts.WindowsDidNotSayWhatIsPlaying) is not { } offered)
        {
            return;
        }

        _offered = [.. RecorderScreen.ProgramsOnOffer(offered, followingNow: null)];

        _sources =
        [
            RecorderSource.TheWholeMachine,
            .. _offered.Select(program => RecorderSource.Following(program.Process)),
        ];
    }

    private string NameOf(RecorderSource source) => source.IsTheWholeMachine
        ? In(UiTexts.EverythingThisMachinePlays)
        : Named(
            source.Follow!,
            _offered.FirstOrDefault(program => program.Process.Id == source.Follow!.Id)?.Title ?? string.Empty);

    private static string Named(AudioProcess program, string title) =>
        title.Length == 0 ? program.Name : DisplayFormatter.Beside(program.Name, title);

    private T? Ask<T>(Func<T> machine, UiText unanswered)
        where T : class
    {
        try
        {
            return machine();
        }
        catch (AudioCaptureException wouldNotSay)
        {
            Say(unanswered);
            Dump(wouldNotSay.Message);
            return null;
        }
    }

    private void OnMicrophoneChosen(object? sender, int chosen)
    {
        if (chosen < 0 || chosen >= _microphones.Length)
        {
            return;
        }

        var screen = Screen();

        if (screen.State == RecorderState.Choosing)
        {
            _chosen = _chosen with { Microphone = _microphones[chosen] };
            KeepTheMicrophone();
            Refresh();
        }
        else if (screen.Allows(RecorderPress.ChangeTheMicrophone))
        {
            ChangeTheMicrophoneTo(_microphones[chosen]);
        }
    }

    private void OnSourceChosen(object? sender, int chosen)
    {
        if (chosen < 0 || chosen >= _sources.Length)
        {
            return;
        }

        var screen = Screen();

        if (screen.State == RecorderState.Choosing)
        {
            _chosen = _chosen with { Source = _sources[chosen] };
            KeepTheSource();
            Refresh();
        }
        else if (screen.Allows(RecorderPress.ChangeTheSource))
        {
            ChangeTheSourceTo(_sources[chosen]);
        }
    }

    private void OnSpokenChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || SpokenPicker.SelectedIndex < 0)
        {
            return;
        }

        _chosen = _chosen with { Spoken = Spoken[SpokenPicker.SelectedIndex].Tag };
        Refresh();
    }

    private void OnSourcesOpened(object? sender, EventArgs e)
    {
        var screen = Screen();

        if (screen.State == RecorderState.Choosing)
        {
            ReadThePrograms();

            var chosen = _chosen.AsTheSourcesAreNow(_sources).WithTheDefaults(_microphones);
            var dropped = chosen != _chosen;
            _chosen = chosen;

            FillTheSources();

            if (dropped)
            {
                Refresh();
            }

            return;
        }

        if (screen.State.IsRecording())
        {
            ReadThePrograms();

            if (_chosen.Source is { IsTheWholeMachine: false } following && !_sources.Contains(following))
            {
                _sources = [.. _sources, following];
            }

            FillTheSources();
        }
    }

    private void OnMicrophonesOpened(object? sender, EventArgs e)
    {
        if (Screen().State != RecorderState.Choosing)
        {
            return;
        }

        LookAtTheMicrophonesAgain();
        FillTheMicrophones();
        Refresh();
    }

    private void OnTheDevicesChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _lookQueued, 1) == 0)
        {
            _drawnOn.TryEnqueue(LookAtTheDevicesAgain);
        }
    }

    private void LookAtTheDevicesAgain()
    {
        Interlocked.Exchange(ref _lookQueued, 0);

        if (_closed)
        {
            return;
        }

        if (Screen().State == RecorderState.Choosing)
        {
            LookAtTheMicrophonesAgain();
            FillThePickers();

            if (_listening is null)
            {
                _listeningTo = null;
            }

            Refresh();
        }
    }

    private void LookAtTheMicrophonesAgain()
    {
        var microphones = Ask(AudioDevices.Microphones, UiTexts.WindowsDidNotSayWhatMicrophonesThereAre);

        if (microphones is null)
        {
            return;
        }

        _microphones = [.. microphones];

        var chosen = _chosen.AsTheMicrophonesAreNow(_microphones);
        var gone = _chosen.Microphone is not null && chosen.Microphone is null;
        _chosen = chosen.WithTheDefaults(_microphones);

        if (gone)
        {
            Say(UiTexts.TheMicrophoneChosenIsNoLongerThere);
        }
    }

    private void ShowWhatTheRoomIsShowing(RecorderScreen screen)
    {
        var room = TheSubScreenWithTheRoom();

        foreach (var candidate in TheSubScreens().Select(sub => sub.Screen))
        {
            var has = ReferenceEquals(candidate, room);

            if (has != AnimationHelper.IsShowing(candidate))
            {
                if (has)
                {
                    AnimationHelper.Fade(candidate, arriving: true);
                }
                else
                {
                    AnimationHelper.Put(candidate, showing: false);
                }
            }
        }

        PlaceTheSubScreens(screen);

        Meetings.Visibility = room is null ? Visibility.Visible : Visibility.Collapsed;

        BackButton.Visibility = room is null ? Visibility.Collapsed : Visibility.Visible;
        BackButton.IsEnabled = TheRoomMayBeLeft();
        SettingsButton.Visibility = room is null ? Visibility.Visible : Visibility.Collapsed;
        ShowTheReport();

        var travels = room is null && !_aSubScreenHadTheRoom;

        if (screen.TheRecorderIsOnScreen != AnimationHelper.IsShowing(RecordingCard))
        {
            if (travels)
            {
                AnimationHelper.ArriveOrLeave(RecordingCard, screen.TheRecorderIsOnScreen, Move.Travelling);
            }
            else
            {
                AnimationHelper.Put(RecordingCard, screen.TheRecorderIsOnScreen);
            }
        }

        if (screen.TheStripIsOnScreen != AnimationHelper.IsShowing(TheStrip))
        {
            if (travels)
            {
                AnimationHelper.ArriveOrLeave(TheStrip, screen.TheStripIsOnScreen, Move.Travelling);
            }
            else
            {
                AnimationHelper.Put(TheStrip, screen.TheStripIsOnScreen);
            }
        }

        _aSubScreenHadTheRoom = room is not null;
    }

    private void ShowTheReport()
    {
        TheReport.Visibility = _report.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        PlaceTheSubScreens(Screen());
    }

    private void PlaceTheSubScreens(RecorderScreen screen)
    {
        var rowAbove = screen.TheStripIsOnScreen || _report.Count > 0;

        foreach (var candidate in TheSubScreens().Select(sub => sub.Screen))
        {
            Grid.SetRow(candidate, rowAbove ? 3 : 1);
            Grid.SetRowSpan(candidate, rowAbove ? 1 : 3);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e) => GoBack();

    private void OnBackAccelerated(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (TheSubScreenWithTheRoom() is null)
        {
            return;
        }

        args.Handled = true;
        GoBack();
    }

    private void GoBack()
    {
        if (Content.XamlRoot is { } root
            && VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(popup => popup.Child is ContentDialog))
        {
            return;
        }

        TheSubScreens().FirstOrDefault(sub => sub.HasTheRoom).GoBack?.Invoke();
    }

    private bool TheRoomMayBeLeft() =>
        TheSubScreens().FirstOrDefault(sub => sub.HasTheRoom) is not { Screen: not null } room || room.MayBeLeft;

    private async Task<bool> ConfirmAsync(ConfirmationRequest asked)
    {
        var dialogue = new ContentDialog
        {
            Style = (Style)Application.Current.Resources["Notice"],
            Title = asked.Title,
            Content = new TextBlock
            {
                Text = asked.Says,
                Style = (Style)Application.Current.Resources["BodyText"],
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = asked.Confirm,
            CloseButtonText = asked.Cancel,
            XamlRoot = Content.XamlRoot,
            RequestedTheme = ((FrameworkElement)Content).ActualTheme,
        };

        return await dialogue.ShowAsync() == ContentDialogResult.Primary;
    }

    private void OnLeftTheMeeting()
    {
        Meetings.ViewModel.Reload();
        Refresh();
    }

    private void OnClassifyTheMeeting(Guid meeting)
    {
        Classifying.ViewModel.Show(meeting);
        Refresh();
    }

    private void OnNameTheVoices(Guid meeting)
    {
        Voices.ViewModel.Show(meeting);
        Refresh();
    }

    private void OnCorrectWords(CorrectionRequest asked)
    {
        Corrections.ViewModel.Show(asked.Meeting, asked.AsWritten);
        Refresh();
    }

    private void OnNodeChosen(Guid node)
    {
        NodeStory.ViewModel.Show(node);
        Refresh();
    }

    private void LeaveTheNode()
    {
        NodeStory.ViewModel.Close();
        Refresh();
    }

    private void OnMeetingChosenFromANode(Guid meeting)
    {
        NodeStory.ViewModel.Close();
        Reading.ViewModel.Show(meeting);
        Refresh();
    }

    private void OnFiled(Guid meeting)
    {
        Reading.ViewModel.Refresh();

        if (SomebodyIsUnnamedOn(meeting))
        {
            Voices.ViewModel.Show(meeting);
        }

        Refresh();
    }

    private bool SomebodyIsUnnamedOn(Guid meeting)
    {
        if (_corpus.Folder is not { } folder)
        {
            return false;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);

            return new MeetingVoices(context, TimeProvider.System)
                .Heard(meeting)
                .Voices
                .Any(voice => voice.PersonId is null && !voice.SettledByTheRecording);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable) || unreadable is MeetingStageException)
        {
            return false;
        }
    }

    private void OnVoicesNamed()
    {
        Reading.ViewModel.Refresh();
        Refresh();
    }

    private void LeaveTheVoices()
    {
        Voices.ViewModel.Close();
        Refresh();
    }

    private void LeaveTheCorrections()
    {
        Corrections.ViewModel.Close();
        Reading.ViewModel.Refresh();
        Voices.ViewModel.Refresh();
        Refresh();
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        Settings.ViewModel.Show();
        Refresh();
    }

    private void OnLeftTheSettings()
    {
        Settings.ViewModel.Close();
        Meetings.ViewModel.Reload();
        Refresh();
    }

    private void OnOpenPackagingChecks(object sender, RoutedEventArgs e) =>
        PackagingChecksAsked?.Invoke(this, EventArgs.Empty);

    private async void OnRecord(object sender, RoutedEventArgs e)
    {
        if (!Screen().Allows(RecorderPress.Start) || _corpus.Folder is not { } folder)
        {
            return;
        }

        if (_chosen.Source is { IsTheWholeMachine: false })
        {
            var running = Ask(AudioProcesses.Running, UiTexts.WindowsDidNotSayWhatIsPlaying) ?? [];

            if (_chosen.AsTheSourcesAreNow(
                    [RecorderSource.TheWholeMachine, .. running.Select(RecorderSource.Following)])
                is var still && still != _chosen)
            {
                ReadThePrograms();
                _chosen = still.WithTheDefaults(_microphones);
                FillThePickers();
                Say(UiTexts.ThatProgramIsNoLongerRunning);
                Refresh();
                return;
            }
        }

        var chosen = _chosen;

        _report.Clear();
        _nothingCame = false;
        _wentAway = false;
        _taken = false;
        _openingAnotherProgram = false;
        _changingTheMicrophone = false;

        _channels = [];
        _words.Forget();

        TheOthers.ForgetTheLoudestMoment();
        Mine.ForgetTheLoudestMoment();
        _step = RecorderStep.Starting;
        Refresh();

        try
        {
            await _listeningWork;

            var started = await Task.Run(() =>
            {
                folder.Create();
                var context = CorpusDatabase.OpenMigrated(folder);

                try
                {
                    return (Context: context, Recording: MeetingRecording.Start(
                        context,
                        chosen.Spoken!,
                        chosen.Microphone!,
                        chosen.Source!.Follow,
                        Now()));
                }
                catch
                {
                    context.Dispose();
                    throw;
                }
            });

            if (_closed)
            {
                started.Recording.Dispose();
                started.Context.Dispose();
                return;
            }

            _context = started.Context;
            _recording = started.Recording;
            _watch.Start();
            _meters.Start();

            ReadTheDevices();
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say(UiTexts.TheRecordingCouldNotStart);
            Dump(refused.Message);
        }
        finally
        {
            _step = RecorderStep.Nothing;

            if (!_closed)
            {
                Refresh();
            }
        }
    }

    private void OnPause(object sender, RoutedEventArgs e)
    {
        if (_recording is not { } recording)
        {
            return;
        }

        var screen = Screen();
        var resuming = screen.Allows(RecorderPress.Resume);

        if (!resuming && !screen.Allows(RecorderPress.Pause))
        {
            return;
        }

        try
        {
            if (resuming)
            {
                recording.Resume();
            }
            else
            {
                recording.Pause();
            }
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say(UiTexts.ThePauseCouldNotBeChanged);
            Dump(refused.Message);
        }

        Refresh();
    }

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        if (_recording is not { } recording || _context is not { } context || !Screen().Allows(RecorderPress.Stop))
        {
            return;
        }

        _watch.Stop();
        _meters.Stop();
        _step = RecorderStep.Finishing;

        Meetings.ViewModel.SavingMeeting = recording.MeetingId;
        Meetings.ViewModel.Reload();

        Refresh();

        try
        {
            var told = new Watching(_drawnOn, ShowTheSave);

            await Task.Run(() =>
            {
                try
                {
                    recording.Stop(Now(), told);
                }
                finally
                {
                    context.Dispose();
                }
            });
        }
        catch (Exception broke) when (ScreenFailures.Reportable(broke))
        {
            recording.Dispose();
            Say(UiTexts.TheMeetingCouldNotBeMade);
            Dump(broke.Message);
        }
        finally
        {
            _context = null;
            _recording = null;
            _step = RecorderStep.Nothing;

            _saving = null;
            Meetings.ViewModel.SavingMeeting = null;

            _changingTheMicrophone = false;
            _openingAnotherProgram = false;
            ReadThePrograms();
            _chosen = _chosen.AsTheSourcesAreNow(_sources).WithTheDefaults(_microphones);

            if (!_closed)
            {
                LookAtTheMicrophonesAgain();
                FillThePickers();
                Refresh();

                Meetings.ViewModel.Reload();
            }
        }
    }

    private async void OnRecordTheWholeMachine(object sender, RoutedEventArgs e)
    {
        if (_recording is not { } recording || !Screen().Allows(RecorderPress.RecordTheWholeMachine))
        {
            return;
        }

        _taken = true;
        Refresh();

        try
        {
            await Task.Run(recording.RecordTheWholeMachine);

            _chosen = _chosen with { Source = RecorderSource.TheWholeMachine };
            KeepTheSource();
            _nothingCame = false;
            _wentAway = false;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say(UiTexts.TheWholeMachineCouldNotBeRecorded);
            Dump(refused.Message);
        }
        finally
        {
            _taken = false;

            if (!_closed)
            {
                FillThePickers();
                Refresh();
            }
        }
    }

    private void OnChooseAnotherProgram(object sender, RoutedEventArgs e)
    {
        if (!Screen().Allows(RecorderPress.ChooseAnotherProgram))
        {
            return;
        }

        TheOthers.Open();
    }

    private async void ChangeTheSourceTo(RecorderSource source)
    {
        if (_recording is not { } recording)
        {
            return;
        }

        try
        {
            if (source.Follow is { } program)
            {
                var running = Ask(AudioProcesses.Running, UiTexts.WindowsDidNotSayWhatIsPlaying);

                if (running is null)
                {
                    return;
                }

                if (!running.Contains(program))
                {
                    Say(UiTexts.ThatProgramStoppedBeforeTheOthersMoved, program.Name);
                    return;
                }
            }
            else if (recording.FollowingNow is null)
            {
                return;
            }

            _openingAnotherProgram = true;
            Refresh();

            await Task.Run(() =>
            {
                if (source.Follow is { } program)
                {
                    recording.FollowAnotherProgram(program);
                }
                else
                {
                    recording.RecordTheWholeMachine();
                }
            });

            _chosen = _chosen with { Source = source };
            KeepTheSource();
            _nothingCame = false;
            _wentAway = false;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                if (source.Follow is { } program)
                {
                    Say(UiTexts.AnotherProgramCouldNotBeFollowed, program.Name);
                }
                else
                {
                    Say(UiTexts.TheWholeMachineCouldNotBeRecorded);
                }

                Dump(refused.Message);
            }
        }
        finally
        {
            _openingAnotherProgram = false;

            if (!_closed)
            {
                FillThePickers();
                Refresh();
            }
        }
    }

    private async void ChangeTheMicrophoneTo(AudioDevice microphone)
    {
        if (_recording is not { } recording)
        {
            return;
        }

        _changingTheMicrophone = true;
        Refresh();

        try
        {
            await Task.Run(() => recording.RecordFrom(microphone));

            _chosen = _chosen with { Microphone = microphone };
            KeepTheMicrophone();
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Say(UiTexts.TheMicrophoneCouldNotBeChanged);
                Dump(refused.Message);
            }
        }
        finally
        {
            _changingTheMicrophone = false;

            if (!_closed)
            {
                FillTheMicrophones();
                Refresh();
            }
        }
    }

    private async void OnTryTheMicrophoneAgain(object sender, RoutedEventArgs e)
    {
        if (_recording is not { } recording
            || !Screen().Allows(RecorderPress.TryTheMicrophoneAgain))
        {
            return;
        }

        _openingTheMicrophoneAgain = true;
        Refresh();

        try
        {
            await Task.Run(recording.OpenTheMicrophoneAgain);

            if (!_closed)
            {
                Say(UiTexts.TheMicrophoneIsRecordingAgain);
            }
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Say(UiTexts.TheMicrophoneCouldNotBeOpenedAgain);
                Dump(refused.Message);
            }
        }
        finally
        {
            _openingTheMicrophoneAgain = false;

            if (!_closed)
            {
                Refresh();
            }
        }
    }

    private void OnWatch(object? sender, object e)
    {
        if (_recording is not { } recording || _step != RecorderStep.Nothing)
        {
            return;
        }

        if (!_wentAway
            && !_openingAnotherProgram
            && recording.TheProgramWentAway())
        {
            _wentAway = true;
            Refresh();
            return;
        }

        if (!_nothingCame
            && !_openingAnotherProgram
            && !recording.IsPaused
            && recording.HeardNothingFromTheProgram())
        {
            _nothingCame = true;
            Refresh();
            return;
        }

        var screen = Screen();
        var clock = ClockAt(screen.State);

        ShowTheClock(clock);
        ShowTheStrip(screen, clock);
    }

    private void OnMeters(object? sender, object e) =>
        App.Crashes.Guard(nameof(OnMeters), () => TickTheMeters());

    private void TickTheMeters()
    {
        if (_step != RecorderStep.Nothing)
        {
            return;
        }

        if (_recording is null)
        {
            if (_listening is not { } listening)
            {
                return;
            }

            if (listening.AnySourceEnded)
            {
                ListenTo(null);
                ShowTheMeters(Screen());
                return;
            }
        }

        ReadTheDevices();
        ShowTheMeters(Screen());
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        App.Crashes.Guard(nameof(OnActivated), () =>
        {
            _windowIsActive = args.WindowActivationState != WindowActivationState.Deactivated;
            ListenAsTheScreenAsks(Screen());
        });
    }

    private void ListenAsTheScreenAsks(RecorderScreen screen)
    {
        var wanted = !_closed
            && _windowIsActive
            && screen.State == RecorderState.Choosing
            && screen.TheRecorderIsOnScreen
            && (_chosen.Microphone is not null || _chosen.Source is not null);

        ListenTo(wanted ? (_chosen.Microphone, _chosen.Source) : null);
    }

    private void ListenTo((AudioDevice? Microphone, RecorderSource? Source)? pair)
    {
        if (pair == _listeningTo)
        {
            return;
        }

        _listeningTo = pair;
        var asked = Interlocked.Increment(ref _listeningAsked);

        var before = _listening;
        _listening = null;
        _channels = [];
        _words.Forget();

        if (pair is null)
        {
            _meters.Stop();
        }

        _listeningWork = OpenWhatIsAsked(_listeningWork, before, pair, asked);
    }

    private async Task OpenWhatIsAsked(
        Task previous,
        ListeningBeforeAMeeting? letGo,
        (AudioDevice? Microphone, RecorderSource? Source)? pair,
        int asked)
    {
        try
        {
            await previous;

            ListeningBeforeAMeeting? opened = null;

            await Task.Run(() =>
            {
                letGo?.Dispose();

                if (pair is { } wanted && asked == Volatile.Read(ref _listeningAsked))
                {
                    opened = ListeningBeforeAMeeting.Open(wanted.Microphone, wanted.Source);
                }
            });

            if (opened is null)
            {
                return;
            }

            if (_closed || asked != Volatile.Read(ref _listeningAsked))
            {
                await Task.Run(opened.Dispose);
                return;
            }

            _listening = opened;
            TheOthers.ForgetTheLoudestMoment();
            Mine.ForgetTheLoudestMoment();
            _meters.Start();

            var refused = string.Join(Environment.NewLine, opened.Refused);

            if (refused.Length > 0 && refused != _lastRefusedToListen)
            {
                Say(UiTexts.TheSourcesCouldNotBeListenedTo);
                Dump(refused);
            }

            _lastRefusedToListen = refused;
        }
        catch (Exception refused)
        {
            if (!_closed)
            {
                Say(UiTexts.TheSourcesCouldNotBeListenedTo);
                Dump(refused.Message);
            }
        }
    }

    private void OfferTheLastLanguageAgain()
    {
        if (_corpus.Folder is not { } folder || !CorpusDatabase.HoldsACorpus(folder))
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);

            if (RecorderChoices.SpokenLastTime(context, Spoken.Select(offered => offered.Tag).ToHashSet()) is { } last)
            {
                _chosen = _chosen with { Spoken = last };
            }
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        _watch.Stop();
        _meters.Stop();

        ListenTo(null);

        Meetings.ViewModel.Dispose();

        Reading.ViewModel.Close();
        Classifying.ViewModel.Close();
        Voices.ViewModel.Close();
        App.GetService<IMessenger>().UnregisterAll(this);
        Corrections.ViewModel.Close();

        Settings.ViewModel.Closing();

        _devices?.Dispose();

        if (_step != RecorderStep.Nothing)
        {
            return;
        }

        _recording?.Dispose();
        _context?.Dispose();
        _recording = null;
        _context = null;
    }

    private static UtcTimestamp Now() => UtcTimestamp.From(TimeProvider.System.GetUtcNow());

    private void KeepTheMicrophone() => Keep(() => _sourcesKept.KeepTheMicrophone(_chosen.Microphone!));

    private void KeepTheSource() => Keep(() => _sourcesKept.KeepTheSource(_chosen.Source!));

    private void Keep(Action write)
    {
        try
        {
            write();
        }
        catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException)
        {
            if (!_toldTheSourcesWereNotKept)
            {
                _toldTheSourcesWereNotKept = true;
                Say(UiTexts.TheSourcesWereNotKept);
            }
        }
    }

    private void Say(UiText text, params object?[] values)
    {
        _report.Add(TextLine.Says(text, values));
        Render();
    }

    private void Dump(string line)
    {
        _report.Add(TextLine.Data(line));
        Render();
    }

    private void Status(UiText text, params object?[] values)
    {
        _status.Says(text, values);
        Render();
    }

    private void Hush()
    {
        _status.Nothing();
        Render();
    }

    private void Render()
    {
        OutputText.Text = string.Join(Environment.NewLine, _report.Select(line => line.In(_language)));
        StatusText.Text = _status.In(_language);
        ShowTheReport();
    }

    private sealed class Watching(DispatcherQueue drawnOn, Action<SavingWork> show)
        : IProgress<SavingWork>
    {
        public void Report(SavingWork value) => drawnOn.TryEnqueue(() => show(value));
    }
}
