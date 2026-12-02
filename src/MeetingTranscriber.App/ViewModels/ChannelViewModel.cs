using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Recorder;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class ChannelViewModel(string id, Action<int> chose, Action opened) : ObservableObject
{
    // The words under the bar say the loudest of a quarter second, not the last reading, which may
    // fall between two words.
    private const long WordsEvery = 250;

    private bool _filling;
    private float? _loudest;
    private ChannelReading? _heard;
    private ChannelReading? _said;
    private long? _saidAt;

    public string Id { get; } = id;

    public string RoleId => Id + "Role";

    [ObservableProperty]
    public partial string Role { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PickerName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> Options { get; private set; } = [];

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial bool IsEnabled { get; internal set; }

    [ObservableProperty]
    public partial ChannelReading? Reading { get; private set; }

    [ObservableProperty]
    public partial bool IsAlarming { get; private set; }

    [ObservableProperty]
    public partial double Peak { get; private set; } = double.NaN;

    [ObservableProperty]
    public partial string Loudness { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string LoudestText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Opacity { get; private set; } = 1;

    public void Opened() => opened();

    public void Describe(string role, string picker)
    {
        Role = role;
        PickerName = picker;
    }

    public void Offer(IReadOnlyList<string> options, int selected)
    {
        _filling = true;
        try
        {
            Options = options;
            SelectedIndex = selected;
        }
        finally
        {
            _filling = false;
        }
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (!_filling && value >= 0)
        {
            chose(value);
        }
    }

    public void Forget()
    {
        _loudest = null;
        _heard = _said = null;
        _saidAt = null;
        Show(null, noSignal: false);
    }

    public void Show(ChannelReading? reading, bool noSignal)
    {
        if (reading is not null)
        {
            Hear(reading);
        }

        if (reading is { IsSilent: false })
        {
            _loudest = Math.Max(_loudest ?? float.MinValue, reading.Level.Decibels);
        }

        var died = reading is { Stopped: true };
        var loudest = died || noSignal ? null : _loudest;

        Reading = reading;
        IsAlarming = died || noSignal;
        Peak = loudest is { } peak && !MeterScale.IsBelowTheFloor(peak) ? peak : double.NaN;
        Opacity = died ? 0.62 : 1;
        Loudness = reading switch
        {
            null => string.Empty,
            { StoppedAt: { } cut } => "Recorder_ItWasCutOffAt".GetLocalized(DisplayFormatter.TimeOfDay(cut)),
            _ when noSignal => "Recorder_NoSignal".GetLocalized(),
            _ => (_said ?? reading).Loudness ?? "Recorder_NothingIsArriving".GetLocalized(),
        };
        LoudestText = reading is null || loudest is null
            ? string.Empty
            : "Recorder_TheLoudestSoFar".GetLocalized(MeterScale.IsBelowTheFloor(loudest.Value)
                ? MeterScale.BelowTheFloor
                : loudest.Value.ToString("0.0", CultureInfo.InvariantCulture));
    }

    private void Hear(ChannelReading reading)
    {
        var now = Environment.TickCount64;
        _saidAt ??= now;
        _heard = _heard is null ? reading : ChannelReading.Loudest(_heard, reading);

        if (now - _saidAt >= WordsEvery)
        {
            _said = _heard;
            _heard = null;
            _saidAt = now;
        }
    }
}
