using System.Diagnostics;
using System.Globalization;

using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using Windows.Foundation;

namespace MeetingTranscriber.App.Controls;

public sealed partial class ChannelMeter : UserControl
{
    private const double BarHeight = 20;

    private const double PeakStandsProud = 4;

    private const double SegmentWidth = 3;

    private const double SegmentGap = 3;

    private readonly (Canvas Layer, string Segment)[] _layers;

    private float? _loudestSoFar;

    private double? _shown;

    private double _read = MeterScale.Quietest;

    private long _lastFrame;

    private bool _falling;

    private bool _died;

    private bool _noSignal;

    public ChannelMeter()
    {
        InitializeComponent();

        _layers =
        [
            (TrackLayer, "TrackSegment"),
            (HotZoneLayer, "HotZoneSegment"),
            (LevelLayer, "LevelSegment"),
            (ClippedLayer, "ClippedSegment"),
        ];

        Loaded += (_, _) => KeepFalling();
        Unloaded += (_, _) => StopFalling();
    }

    public string ChannelName
    {
        get => AutomationProperties.GetName(Bar);
        set => AutomationProperties.SetName(Bar, value);
    }

    public float? LoudestSoFar => _died || _noSignal ? null : _loudestSoFar;

    public string LoudestSoFarSaid
    {
        get => Peak.Text;
        set => Peak.Text = value;
    }

    public string LoudnessSaid
    {
        get => Level.Text;
        set => Level.Text = value;
    }

    public void ForgetTheLoudestMoment()
    {
        _loudestSoFar = null;
        Show(null, noSignal: false);
    }

    public void Show(ChannelReading? reading, bool noSignal)
    {
        _noSignal = noSignal;

        if (reading is { IsSilent: false })
        {
            _loudestSoFar = _loudestSoFar is { } loudest
                ? Math.Max(loudest, reading.Level.Decibels)
                : reading.Level.Decibels;
        }

        var died = reading is { Stopped: true };
        var moved = died != _died;
        _died = died;

        if (reading is null || died)
        {
            _shown = null;
            _read = MeterScale.Quietest;
        }
        else
        {
            _read = reading.IsSilent ? MeterScale.Quietest : reading.Level.Decibels;

            if (_read > (_shown ?? MeterScale.Quietest) || (_shown is null && !reading.IsSilent))
            {
                _shown = Math.Max(_read, MeterScale.Quietest);
            }
        }

        Draw();
        KeepFalling();

        var levelInk = Chrome(died || noSignal ? "PeakText" : "InkText");

        if (!ReferenceEquals(Level.Style, levelInk))
        {
            Level.Style = levelInk;
        }

        if (moved)
        {
            PaintTheScale(ScaleUnderTheBar.ActualWidth);
        }
    }

    private void Draw()
    {
        var width = Bar.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        var hotFrom = MeterScale.Along(MeterScale.HotFrom) * width;
        double? asFullAs = _shown is { } shown ? MeterScale.Along((float)shown) : null;
        var to = (asFullAs ?? 0) * width;

        ShowOnly(TrackLayer, 0, width);

        ShowOnly(HotZoneLayer, hotFrom, _died ? hotFrom : width);

        ShowOnly(LevelLayer, 0, asFullAs is null ? 0 : to);
        ShowOnly(ClippedLayer, hotFrom, asFullAs is null ? hotFrom : Math.Max(hotFrom, to));

        RetainedPeak.Visibility = LoudestSoFar is null ? Visibility.Collapsed : Visibility.Visible;

        if (LoudestSoFar is { } loudest)
        {
            RetainedPeak.Height = BarHeight + (PeakStandsProud * 2);
            RetainedPeak.Margin = new Thickness(
                Math.Clamp(MeterScale.Along(loudest) * width, 0, Math.Max(0, width - RetainedPeak.Width)),
                -PeakStandsProud,
                0,
                -PeakStandsProud);
        }
    }

    private void KeepFalling()
    {
        var anythingToFall = IsLoaded && _shown is { } shown
            && shown > MeterScale.Quietest && shown > _read;

        if (anythingToFall && !_falling)
        {
            _lastFrame = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnFrame;
            _falling = true;
        }
        else if (!anythingToFall)
        {
            StopFalling();
        }
    }

    private void StopFalling()
    {
        if (_falling)
        {
            CompositionTarget.Rendering -= OnFrame;
            _falling = false;
        }
    }

    private void OnFrame(object? sender, object e)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds;
        _lastFrame = now;

        if (_shown is not { } shown)
        {
            StopFalling();
            return;
        }

        var fallen = MeterBallistics.Fall(shown, _read, elapsed);
        if (fallen != shown)
        {
            _shown = fallen;
            Draw();
        }

        KeepFalling();
    }

    private static void ShowOnly(Canvas layer, double from, double to) =>
        layer.Clip = new RectangleGeometry { Rect = new Rect(from, 0, Math.Max(0, to - from), BarHeight) };

    private void OnBarResized(object sender, SizeChangedEventArgs e)
    {
        foreach (var (layer, named) in _layers)
        {
            layer.Children.Clear();

            for (var x = 0d; x < e.NewSize.Width; x += SegmentWidth + SegmentGap)
            {
                var segment = new Rectangle
                {
                    Width = Math.Min(SegmentWidth, e.NewSize.Width - x),
                    Height = BarHeight,
                    Style = Chrome(named),
                };

                Canvas.SetLeft(segment, x);
                layer.Children.Add(segment);
            }
        }

        Draw();
    }

    private void OnScaleResized(object sender, SizeChangedEventArgs e) =>
        PaintTheScale(e.NewSize.Width);

    private void PaintTheScale(double width)
    {
        if (width <= 0)
        {
            return;
        }

        ScaleUnderTheBar.Children.Clear();

        foreach (var mark in MeterScale.Marks)
        {
            var number = new TextBlock
            {
                Text = mark.ToString("0", CultureInfo.InvariantCulture),
                Style = Chrome(InkOf(mark)),
            };

            Canvas.SetLeft(number, MeterScale.Along(mark) * width);
            ScaleUnderTheBar.Children.Add(number);
        }

        ScaleUnderTheBar.UpdateLayout();

        foreach (var number in ScaleUnderTheBar.Children.OfType<TextBlock>())
        {
            Canvas.SetLeft(number, Math.Max(
                0, Math.Min(Canvas.GetLeft(number), width - number.ActualWidth)));
        }
    }

    private string InkOf(float mark) => mark switch
    {
        _ when _died => "TertiaryText",
        MeterScale.HotFrom => "PeakText",
        MeterScale.Loudest => "InkText",
        _ => "TertiaryText",
    };

    private Style Chrome(string named) => (Style)Resources[named];
}
