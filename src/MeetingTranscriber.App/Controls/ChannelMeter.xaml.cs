using System.Diagnostics;
using System.Globalization;

using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Recorder;

using Microsoft.UI.Xaml;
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

    public static readonly DependencyProperty ReadingProperty = DependencyProperty.Register(
        nameof(Reading), typeof(object), typeof(ChannelMeter), new PropertyMetadata(null, (d, _) => ((ChannelMeter)d).OnReadingChanged()));

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(
        nameof(Peak), typeof(double), typeof(ChannelMeter), new PropertyMetadata(double.NaN, (d, _) => ((ChannelMeter)d).Draw()));

    public static readonly DependencyProperty IsAlarmingProperty = DependencyProperty.Register(
        nameof(IsAlarming), typeof(bool), typeof(ChannelMeter), new PropertyMetadata(false));

    public static readonly DependencyProperty LoudnessTextProperty = DependencyProperty.Register(
        nameof(LoudnessText), typeof(string), typeof(ChannelMeter), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty LoudestTextProperty = DependencyProperty.Register(
        nameof(LoudestText), typeof(string), typeof(ChannelMeter), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ChannelNameProperty = DependencyProperty.Register(
        nameof(ChannelName), typeof(string), typeof(ChannelMeter), new PropertyMetadata(string.Empty));

    private readonly (Canvas Layer, string Segment)[] _layers;
    private double? _shown;
    private double _read = MeterScale.Quietest;
    private long _lastFrame;
    private bool _falling;
    private bool _died;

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

    public ChannelReading? Reading
    {
        get => (ChannelReading?)GetValue(ReadingProperty);
        set => SetValue(ReadingProperty, value);
    }

    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    public bool IsAlarming
    {
        get => (bool)GetValue(IsAlarmingProperty);
        set => SetValue(IsAlarmingProperty, value);
    }

    public string LoudnessText
    {
        get => (string)GetValue(LoudnessTextProperty);
        set => SetValue(LoudnessTextProperty, value);
    }

    public string LoudestText
    {
        get => (string)GetValue(LoudestTextProperty);
        set => SetValue(LoudestTextProperty, value);
    }

    public string ChannelName
    {
        get => (string)GetValue(ChannelNameProperty);
        set => SetValue(ChannelNameProperty, value);
    }

    public Style LevelStyle(bool alarming) => Chrome(alarming ? "PeakText" : "InkText");

    private void OnReadingChanged()
    {
        var reading = Reading;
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

        var peak = Peak;
        RetainedPeak.Visibility = double.IsNaN(peak) ? Visibility.Collapsed : Visibility.Visible;

        if (!double.IsNaN(peak))
        {
            RetainedPeak.Height = BarHeight + (PeakStandsProud * 2);
            RetainedPeak.Margin = new Thickness(
                Math.Clamp(MeterScale.Along((float)peak) * width, 0, Math.Max(0, width - RetainedPeak.Width)),
                -PeakStandsProud,
                0,
                -PeakStandsProud);
        }
    }

    // The frame callback is held only while there is something to fall: Rendering fires every frame.
    private void KeepFalling()
    {
        var anythingToFall = IsLoaded && _shown is { } shown && shown > MeterScale.Quietest && shown > _read;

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

    private void OnScaleResized(object sender, SizeChangedEventArgs e) => PaintTheScale(e.NewSize.Width);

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
            Canvas.SetLeft(number, Math.Max(0, Math.Min(Canvas.GetLeft(number), width - number.ActualWidth)));
        }
    }

    private string InkOf(float mark) => mark switch
    {
        _ when _died => "TertiaryText",
        MeterScale.HotFrom => "PeakText",
        MeterScale.Loudest => "InkText",
        _ => "TertiaryText",
    };

    // Styles and never brushes are resolved in code: a brush resolved here keeps the theme it was resolved in.
    private Style Chrome(string named) => (Style)Resources[named];
}
