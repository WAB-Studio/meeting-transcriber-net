using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace MeetingTranscriber.App.Views;

public sealed partial class MainWindow : Window
{
    private readonly CorpusFolder _corpus;
    private readonly List<TextLine> _report = [];
    private readonly ScreenStatus _status = new();
    private readonly AddPersonDialog _askingWhoTheyAre = new();
    private readonly DispatcherQueue _drawnOn;
    private UiLanguage _language;
    private bool _aSubScreenHadTheRoom;
    private bool _closed;
    private IReadOnlyList<PixelRect> _caption = [];

    public MainWindow(UiLanguage language, CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        _language = language;
        _corpus = corpus;

        InitializeComponent();

        _drawnOn = DispatcherQueue;
        Closed += OnClosed;

        ExtendTheBarIntoTheTitleBar();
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

        messenger.Register<MainWindow, ReportRequest>(this, (window, asked) => window.Add(asked.Line));
        messenger.Register<MainWindow, ReportCleared>(this, (window, _) => window.ClearTheReport());

        Settings.ViewModel.Open(AppWindow.Id);
        Recorder.ViewModel.PropertyChanged += (_, _) => OnRecorderChanged();
        Recorder.ViewModel.Start();

        Refresh();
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

        Render();
        Recorder.ReadIn();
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

    private void Refresh()
    {
        if (_corpus.Refusal is null)
        {
            Hush();
        }
        else
        {
            Status(UiTexts.ChangeWhereTheCorpusIsFromSettings);
        }

        ShowWhatTheRoomIsShowing();
    }

    private void OnRecorderChanged()
    {
        var recorder = Recorder.ViewModel;
        Settings.ViewModel.ARecordingIsUnderWay = recorder.IsInAMeeting;

        if (Meetings.ViewModel.SavingMeeting != recorder.SavingMeeting)
        {
            Meetings.ViewModel.SavingMeeting = recorder.SavingMeeting;
            Meetings.ViewModel.Reload();
        }

        PlaceTheSubScreens();
    }

    private void ShowWhatTheRoomIsShowing()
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

        Meetings.Visibility = room is null ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = room is null ? Visibility.Collapsed : Visibility.Visible;
        BackButton.IsEnabled = TheRoomMayBeLeft();
        SettingsButton.Visibility = room is null ? Visibility.Visible : Visibility.Collapsed;

        Recorder.Show(!Meetings.ViewModel.IsExpanded && room is null, travel: room is null && !_aSubScreenHadTheRoom);
        ShowTheReport();

        _aSubScreenHadTheRoom = room is not null;
    }

    private void ShowTheReport()
    {
        TheReport.Visibility = _report.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaceTheSubScreens();
    }

    private void PlaceTheSubScreens()
    {
        var rowAbove = Recorder.ViewModel.IsStripShown || _report.Count > 0;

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

    private void OnActivated(object sender, WindowActivatedEventArgs args) =>
        App.Crashes.Guard(nameof(OnActivated), () =>
            Recorder.ViewModel.IsWindowActive = args.WindowActivationState != WindowActivationState.Deactivated);

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        Recorder.ViewModel.Dispose();
        Meetings.ViewModel.Dispose();
        Reading.ViewModel.Close();
        Classifying.ViewModel.Close();
        Voices.ViewModel.Close();
        Corrections.ViewModel.Close();
        Settings.ViewModel.Closing();
        App.GetService<IMessenger>().UnregisterAll(this);
    }

    private void Say(UiText text, params object?[] values) => Add(TextLine.Says(text, values));

    private void Add(TextLine line)
    {
        _report.Add(line);
        Render();
    }

    private void ClearTheReport()
    {
        _report.Clear();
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
}
