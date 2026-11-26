using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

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
    private PackagingChecksWindow? _checks;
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

    public static int FrameRow(bool onTheList, bool stripShown, bool hasReport) => onTheList || stripShown || hasReport ? 3 : 1;

    public static int FrameRowSpan(bool onTheList, bool stripShown, bool hasReport) => onTheList || stripShown || hasReport ? 1 : 3;

    // The app's bar is the title bar: the window is dragged by the whole strip down to the bar's bottom,
    // except the back button and the caption buttons, whose width is reserved in the last column.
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

        var rects = CaptionStrip.For(scale, root.ActualWidth, bar.Y + TheApplication.ActualHeight, back, inset);

        if (rects.SequenceEqual(_caption))
        {
            return;
        }

        _caption = rects;
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(
            NonClientRegionKind.Caption,
            [.. rects.Select(r => new Windows.Graphics.RectInt32(r.X, r.Y, r.Width, r.Height))]);
    });

    private void OnOpenPackagingChecks(object sender, RoutedEventArgs e)
    {
        if (_checks is null)
        {
            _checks = new PackagingChecksWindow();
            _checks.Closed += (_, _) => _checks = null;
        }

        _checks.Activate();
    }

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
