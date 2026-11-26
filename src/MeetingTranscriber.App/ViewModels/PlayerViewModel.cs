using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Recording;

using Microsoft.UI.Dispatching;

using Duration = MeetingTranscriber.Domain.Time.Duration;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly AppSession _session;
    private readonly DispatcherQueueTimer _timer;
    private Playback? _playing;
    private bool _moving;
    private double _volumeBeforeMute = 100;

    public PlayerViewModel(AppSession session)
    {
        _session = session;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => OnTick();
    }

    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    [ObservableProperty]
    public partial string? WhyNot { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayLabel), nameof(PlayGlyph))]
    public partial bool IsPlaying { get; private set; }

    [ObservableProperty]
    public partial string At { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string LengthText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Length { get; private set; } = 1;

    [ObservableProperty]
    public partial double Position { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeGlyph), nameof(MuteLabel))]
    public partial double Volume { get; set; } = 100;

    [ObservableProperty]
    public partial IReadOnlyList<double> Marks { get; private set; } = [];

    public string PlayLabel => (IsPlaying ? "Common_Pause".GetLocalized() : "Common_Play".GetLocalized());

    public string PlayGlyph => IsPlaying ? "" : "";

    public string MuteLabel => (Volume > 0 ? "Meeting_Mute".GetLocalized() : "Meeting_Unmute".GetLocalized());

    public string VolumeGlyph => Volume switch
    {
        <= 0 => "",
        <= 66 => "",
        <= 133 => "",
        _ => "",
    };

    public void Open(FileInfo? file, RecordedAudio recorded, IReadOnlyList<Duration> marked)
    {
        Stop();

        if (recorded is not RecordedAudio.Playable || file is null)
        {
            WillNotPlay((recorded switch
            {
                RecordedAudio.NoneYet => "Meeting_ThereIsNoRecordingUnderThisMeetingYet".GetLocalized(),
                RecordedAudio.Removed => "Meeting_TheAudioWasDeleted".GetLocalized(),
                _ => "Meeting_TheRecordingFileIsMissing".GetLocalized(),
            }));
            return;
        }

        try
        {
            _playing = Playback.Of(file);
        }
        catch (Exception wont) when (ScreenFailures.Reportable(wont))
        {
            WillNotPlay(wont.Message);
            return;
        }

        _playing.Volume = (float)(Volume / 100);
        IsShown = true;
        Length = Math.Max(1, _playing.Length.Milliseconds);
        LengthText = DisplayFormatter.Long(_playing.Length);
        ShowWhereItIs();
        Mark(marked);
    }

    public void Mark(IReadOnlyList<Duration> marked)
    {
        var length = _playing?.Length.Milliseconds ?? 0;
        Marks = length <= 0 ? [] : [.. marked.Select(at => Math.Clamp(at.Milliseconds / (double)length, 0, 1))];
    }

    public void Pause()
    {
        _timer.Stop();

        if (_playing is { IsPlaying: true } playing)
        {
            playing.Pause();
            ShowWhereItIs();
        }
    }

    public void Stop()
    {
        _timer.Stop();
        _playing?.Dispose();
        _playing = null;
        IsShown = false;
        IsPlaying = false;
        WhyNot = null;
        Marks = [];
    }

    public void Dispose() => Stop();

    public void GoTo(Duration at)
    {
        if (_playing is { } playing)
        {
            playing.Seek(at);
            ShowWhereItIs();
        }
    }

    [RelayCommand]
    private void PlayOrPause()
    {
        if (_playing is not { } playing)
        {
            return;
        }

        if (playing.IsPlaying)
        {
            playing.Pause();
            _timer.Stop();
        }
        else
        {
            playing.Play();
            _timer.Start();
        }

        ShowWhereItIs();
    }

    [RelayCommand]
    private void Mute() => Volume = Volume > 0 ? 0 : _volumeBeforeMute;

    partial void OnPositionChanged(double value)
    {
        if (!_moving)
        {
            GoTo(Duration.FromMilliseconds((long)value));
        }
    }

    partial void OnVolumeChanged(double value)
    {
        if (value > 0)
        {
            _volumeBeforeMute = value;
        }

        if (_playing is { } playing)
        {
            playing.Volume = (float)(value / 100);
        }
    }

    private void OnTick()
    {
        if (_playing is not { } playing)
        {
            _timer.Stop();
            return;
        }

        if (playing.WhatStoppedIt is { } broke)
        {
            Stop();
            WillNotPlay(broke.Message);
            return;
        }

        if (!playing.IsPlaying)
        {
            _timer.Stop();
        }

        ShowWhereItIs();
    }

    private void WillNotPlay(string why)
    {
        IsShown = false;
        WhyNot = "Meeting_ThisMeetingWillNotPlay".GetLocalized(why);
    }

    private void ShowWhereItIs()
    {
        if (_playing is not { } playing)
        {
            return;
        }

        IsPlaying = playing.IsPlaying;
        At = DisplayFormatter.Long(playing.At);
        _moving = true;
        Position = Math.Clamp(playing.At.Milliseconds, 0, Length);
        _moving = false;
    }
}
