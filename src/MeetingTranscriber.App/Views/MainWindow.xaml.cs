using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class MainWindow : Window
{
#if DEBUG
    private const string Build = " (Dev)";
#else
    private const string Build = "";
#endif

    private readonly INavigationService _navigation = App.GetService<INavigationService>();
    private IReadOnlyList<PixelRect> _caption = [];
    private bool _closed;

    public MainWindow()
    {
        ViewModel = App.GetService<ShellViewModel>();
        InitializeComponent();

        Title = "Common_TheApplicationsName".GetLocalized() + Build;
        TheApplicationsName.Text = Title;
        AppWindow.SetIcon(App.IconPath);
        App.GetService<IThemeService>().Apply(this);
        ExtendTheBarIntoTheTitleBar();

        _navigation.Frame = ContentFrame;
        ViewModel.Start();
        Recorder.ViewModel.Start();

        Activated += OnActivated;
        Closed += OnClosed;
    }

    public ShellViewModel ViewModel { get; }

    public INotificationService Notifications { get; } = App.GetService<INotificationService>();

    public static int FrameRow(bool recorderHasTheRoom, bool stripShown) => recorderHasTheRoom || stripShown ? 2 : 1;

    public static int FrameRowSpan(bool recorderHasTheRoom, bool stripShown) => recorderHasTheRoom || stripShown ? 1 : 2;

    public static InfoBarSeverity Severity(NotificationSeverity severity) => (InfoBarSeverity)severity;

    // The app's bar is the title bar: the window is dragged by the whole strip down to the bar's bottom,
    // except the back button, the settings button and the caption buttons, whose width is reserved in
    // the last column.
    private void ExtendTheBarIntoTheTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        TheApplication.Loaded += (_, _) => Content.XamlRoot.Changed += (_, _) => TheBarMoved();
        TheApplication.LayoutUpdated += (_, _) => TheBarMoved();
        AppWindow.Changed += (_, change) =>
        {
            if (change.DidSizeChange)
            {
                DispatcherQueue.TryEnqueue(TheBarMoved);
            }
        };
    }

    private void TheBarMoved() => App.Crashes.Guard(nameof(TheBarMoved), () =>
    {
        if (_closed || Content is not FrameworkElement root || TheApplication.ActualHeight <= 0)
        {
            return;
        }

        var scale = root.XamlRoot?.RasterizationScale ?? 1;

        if (CaptionStrip.ReservedWidth(AppWindow.TitleBar.RightInset, scale) is not { } inset)
        {
            return;
        }

        CaptionSpace.Width = new GridLength(inset);

        var bar = TheApplication.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        (double Left, double Right)? back = null;

        if (BackButton.Visibility == Visibility.Visible && BackButton.ActualWidth > 0)
        {
            var at = BackButton.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            back = (at.X, at.X + BackButton.ActualWidth);
        }

        // The strip ends where the settings button starts, which is left of the caption buttons.
        var settings = SettingsButton.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        var rects = CaptionStrip.For(scale, root.ActualWidth, bar.Y + TheApplication.ActualHeight, back, root.ActualWidth - settings.X);

        if (rects.SequenceEqual(_caption))
        {
            return;
        }

        _caption = rects;
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(
            NonClientRegionKind.Caption,
            [.. rects.Select(r => new Windows.Graphics.RectInt32(r.X, r.Y, r.Width, r.Height))]);
    });

    private void OnNotificationClosed(InfoBar sender, object args) => Notifications.Dismiss((Notification)sender.DataContext);

    private void OnActivated(object sender, WindowActivatedEventArgs args) =>
        Recorder.ViewModel.IsWindowActive = args.WindowActivationState != WindowActivationState.Deactivated;

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        Recorder.ViewModel.Dispose();
        ViewModel.Dispose();

        if (ReferenceEquals(_navigation.Frame, ContentFrame))
        {
            _navigation.Frame = null;
        }
    }
}
