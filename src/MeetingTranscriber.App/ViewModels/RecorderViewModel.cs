using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Recorder;

using Microsoft.UI.Dispatching;

using Duration = MeetingTranscriber.Domain.Time.Duration;

namespace MeetingTranscriber.App.ViewModels;

public sealed record SavingStep(string Text, bool IsDone, bool IsUnderway)
{
    public double Opacity => IsUnderway ? 1 : 0.65;
}

public sealed partial class RecorderViewModel : ObservableObject, IDisposable
{
    // What the meeting is spoken in, which is the tag Deepgram is asked for; not the language the app is read in.
    private static readonly (string Name, string Tag)[] Languages =
    [
        ("Common_SpanishName".GetLocalized(), "es"),
        ("Common_EnglishName".GetLocalized(), "en"),
    ];

    private readonly AppSession _session;
    private readonly IRecordingService _recorder;
    private readonly IMessenger _messenger;
    private readonly INotificationService _notifications;
    private readonly CommandGuard _guard;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _watch;
    private readonly DispatcherQueueTimer _meters;

    private DeviceChanges? _devices;
    private int _lookQueued;
    private AudioDevice[] _microphones = [];
    private OfferedProgram[] _offered = [];
    private RecorderSource[] _sources = [RecorderSource.TheWholeMachine];
    private AudioDevice? _microphone;
    private RecorderSource? _source;
    private string? _spoken;
    private bool _filling;

    private bool _starting;
    private bool _finishing;
    private SavingWork? _saving;
    private bool _closed;
    private bool _nothingCame;
    private bool _wentAway;
    private string? _othersCapturing;
    private string? _mineCapturing;
    private bool _taken;
    private bool _openingAnotherProgram;
    private bool _changingTheMicrophone;
    private bool _openingTheMicrophoneAgain;
    private bool _toldTheSourcesWereNotKept;

    private (AudioDevice? Microphone, RecorderSource? Source)? _listeningTo;
    private SourcePreview? _listening;
    private Task _listeningWork = Task.CompletedTask;
    private int _listeningAsked;
    private string _lastRefusedToListen = string.Empty;
    private IReadOnlyList<ChannelReading> _channels = [];

    public RecorderViewModel(AppSession session, IRecordingService recorder, IMessenger messenger, INotificationService notifications, CommandGuard guard)
    {
        _session = session;
        _recorder = recorder;
        _messenger = messenger;
        _notifications = notifications;
        _guard = guard;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _watch = _dispatcher.CreateTimer();
        _watch.Interval = TimeSpan.FromSeconds(1);
        _watch.Tick += (_, _) => OnWatch();
        _meters = _dispatcher.CreateTimer();
        _meters.Interval = TimeSpan.FromMilliseconds(50);
        _meters.Tick += (_, _) => App.Crashes.Guard(nameof(TickTheMeters), () => TickTheMeters());

        Others = new("SourcePicker", OnSourceChosen, OnSourcesOpened);
        Mine = new("MicrophonePicker", OnMicrophoneChosen, OnMicrophonesOpened);

        messenger.Register<RecorderViewModel, RecorderRoomChanged>(this, (recorder, room) =>
        {
            recorder.Travels = room.Travel;
            recorder.HasTheRoom = room.HasTheRoom;
        });
    }

    public ChannelViewModel Others { get; }

    public ChannelViewModel Mine { get; }

    public bool Travels { get; private set; }

    [ObservableProperty]
    public partial bool HasTheRoom { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsWindowActive { get; set; } = true;

    [ObservableProperty]
    public partial bool IsInAMeeting { get; private set; }

    [ObservableProperty]
    public partial Guid? SavingMeeting { get; private set; }

    [ObservableProperty]
    public partial bool IsCardShown { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsStripShown { get; private set; }

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial bool IsNextMeetingShown { get; private set; } = true;

    [ObservableProperty]
    public partial bool CanRecord { get; private set; }

    [ObservableProperty]
    public partial string RecordWaitsFor { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanPause { get; private set; }

    [ObservableProperty]
    public partial bool CanStop { get; private set; }

    [ObservableProperty]
    public partial string PauseLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PauseGlyph { get; private set; } = "";

    [ObservableProperty]
    public partial string ClockText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string StripSays { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string StripLine { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> SpokenOptions { get; private set; } = [];

    [ObservableProperty]
    public partial int SpokenIndex { get; set; } = -1;

    [ObservableProperty]
    public partial bool IsSpokenEnabled { get; private set; }

    [ObservableProperty]
    public partial string OthersSentNothing { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string OthersStopped { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string MineStopped { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowsTryAgain { get; private set; }

    [ObservableProperty]
    public partial bool ShowsChangeProgram { get; private set; }

    [ObservableProperty]
    public partial bool ShowsWholeMachine { get; private set; }

    [ObservableProperty]
    public partial bool ShowsWaysOut { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SavingStep> SavingSteps { get; private set; } = [];

    private MeetingRecording? Recording => _recorder.Current;

    private bool IsChoosing => _recorder.HasCorpus && !_starting && !_finishing && Recording is null;

    private bool IsRecording => _recorder.HasCorpus && !_starting && !_finishing && Recording is not null;

    private bool IsPaused => IsRecording && Recording!.IsPaused;

    private bool EitherReportStands => _nothingCame || _wentAway;

    private bool AMoveIsFree => EitherReportStands && !_taken && !_openingAnotherProgram;

    private bool IsSettled => _microphone is not null && _source is not null && !string.IsNullOrWhiteSpace(_spoken);

    private bool NoticeIsShown => AMoveIsFree && IsRecording;

    private bool CanChangeTheSource => IsRecording && !_openingAnotherProgram && !_taken && HasTheRoom;

    private bool CanChangeTheMicrophone => IsRecording && !_changingTheMicrophone && !_openingTheMicrophoneAgain && HasTheRoom;

    private bool CanTryTheMicrophoneAgain =>
        IsRecording && TheMicrophoneDied && !_openingTheMicrophoneAgain && !_changingTheMicrophone;

    private bool CanRecordTheWholeMachine =>
        IsRecording && !IsPaused && AMoveIsFree && _source?.IsTheWholeMachine == false;

    private bool CanChooseAnotherProgram => CanRecordTheWholeMachine && HasTheRoom;

    private IReadOnlyList<ChannelReading> Meters =>
        IsChoosing ? [.. _channels.Select(reading => reading with { StoppedAt = null })]
        : IsRecording ? _channels
        : [];

    private ChannelReading? On(AudioChannel channel) => Meters.FirstOrDefault(reading => reading.Channel == channel);

    private bool TheMicrophoneDied => On(AudioChannel.Microphone)?.Stopped ?? false;

    public void Start()
    {
        var microphones = Ask(_recorder.Microphones, "Recorder_WindowsDidNotSayWhatMicrophonesThereAre".GetLocalized());
        _microphones = [.. microphones ?? []];
        ReadThePrograms();
        ChooseAsLastTime();

        try
        {
            if (_recorder.SpokenLastTime() is { } last && Languages.Any(offered => offered.Tag == last))
            {
                _spoken = last;
            }
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
        }

        if (microphones is { Count: 0 })
        {
            Report("Recorder_NoMicrophoneOnThisMachine".GetLocalized());
        }

        _devices = Ask(_recorder.WatchDevices, "Recorder_WindowsWillNotSayWhenTheDevicesChange".GetLocalized());

        if (_devices is not null)
        {
            _devices.Changed += OnTheDevicesChanged;
        }

        FillThePickers();
        Refresh();
    }

    private void ChooseAsLastTime()
    {
        if (_recorder.LastChosen() is { } last)
        {
            _microphone = last.MicrophoneId is null
                ? null
                : _microphones.FirstOrDefault(device => device.Id.Equals(last.MicrophoneId, StringComparison.OrdinalIgnoreCase));

            if (last.TheWholeMachine)
            {
                _source = RecorderSource.TheWholeMachine;
            }
            else if (last.ProgramName is { } name
                && _offered.Where(program => program.Process.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray() is [var only])
            {
                _source = RecorderSource.Following(only.Process);
            }
        }

        WithTheDefaults();
    }

    private void WithTheDefaults()
    {
        _source ??= RecorderSource.TheWholeMachine;
        _microphone ??= _microphones.FirstOrDefault(device => device.IsDefault);
    }

    private void Refresh()
    {
        var inAMeeting = _starting || _finishing || Recording is not null;
        var paused = IsPaused;

        IsInAMeeting = inAMeeting;
        IsCardShown = HasTheRoom;
        IsStripShown = !HasTheRoom && inAMeeting;
        IsSaving = _finishing;
        IsNextMeetingShown = !_finishing;

        CanRecord = IsChoosing && IsSettled;
        RecordWaitsFor = IsChoosing && _microphone is not null && _source is not null && !CanRecord
            ? "Recorder_PickTheSpokenLanguage".GetLocalized()
            : string.Empty;
        CanPause = IsRecording;
        CanStop = IsRecording;
        PauseLabel = paused ? "Recorder_Resume".GetLocalized() : "Common_Pause".GetLocalized();
        PauseGlyph = paused ? "" : "";

        ShowsWholeMachine = CanRecordTheWholeMachine;
        ShowsChangeProgram = CanChooseAnotherProgram;
        ShowsWaysOut = ShowsWholeMachine || ShowsChangeProgram;

        var choosing = IsChoosing;
        Mine.IsEnabled = choosing || CanChangeTheMicrophone;
        Others.IsEnabled = choosing || CanChangeTheSource;
        IsSpokenEnabled = choosing;

        ShowTheClock();
        ShowTheMeters();
        ShowTheSteps();
        ListenAsAsked();
    }

    private void ShowTheClock()
    {
        var clock = IsRecording ? Ran() : (Duration?)null;
        ClockText = clock is { } ran ? DisplayFormatter.Long(ran) : string.Empty;

        if (!IsStripShown)
        {
            return;
        }

        StripSays = _starting ? "Recorder_TheDevicesAreOpening".GetLocalized()
            : _finishing ? "Recorder_TheMeetingIsBeingSaved".GetLocalized()
            : IsPaused ? "Recorder_TheMeetingIsPaused".GetLocalized()
            : "Recorder_TheMeetingIsBeingRecorded".GetLocalized();

        var following = DisplayFormatter.Beside(Capturing(_source?.Follow?.Name), _microphone?.Name ?? string.Empty);
        StripLine = clock is { } shown ? DisplayFormatter.Beside(DisplayFormatter.Long(shown), following) : following;
    }

    private Duration Ran()
    {
        var recording = Recording!;
        var now = _recorder.Now();
        var opened = recording.Card.StartedAt;
        var since = now > opened ? now - opened : Duration.Zero;
        var paused = recording.PausedFor(now);
        return since > paused ? since - paused : Duration.Zero;
    }

    private void ShowTheMeters()
    {
        var others = On(AudioChannel.Loopback);
        var mine = On(AudioChannel.Microphone);
        var notice = NoticeIsShown;

        Others.Show(others, notice);
        Mine.Show(mine, noSignal: false);

        OthersSentNothing = notice
            ? (_wentAway ? "Recorder_ThatProgramWentAway" : "Recorder_NothingCameFromThatProgram").GetLocalized(Capturing(Recording?.FollowingNow?.Name))
            : string.Empty;
        OthersStopped = Stopped(others, "Recorder_TheOthersChannelStoppedOnItsOwn");
        MineStopped = Stopped(mine, "Recorder_TheMicrophoneChannelStoppedOnItsOwn");
        SayIfMoved(others, ref _othersCapturing);
        SayIfMoved(mine, ref _mineCapturing);
        ShowsTryAgain = CanTryTheMicrophoneAgain;
    }

    private string Stopped(ChannelReading? reading, string key) => reading?.StoppedAt is { } cut
        ? key.GetLocalized(Capturing(reading.Capturing), DisplayFormatter.TimeOfDay(cut))
        : string.Empty;

    // Said once, when the channel lands on another source; the meters keep reading it as moved after that.
    private void SayIfMoved(ChannelReading? reading, ref string? capturing)
    {
        if (reading is { Moved: true } && reading.Capturing != capturing)
        {
            _notifications.Info("Recorder_TheChannelMovedToAnotherDevice".GetLocalized(Capturing(reading.WasCapturing), Capturing(reading.Capturing)));
        }

        capturing = reading?.Capturing;
    }

    private string Capturing(string? capturing) => capturing ?? "Recorder_EverythingThisMachinePlays".GetLocalized();

    private void ShowTheSave(SavingWork underway)
    {
        if (_closed || !_finishing)
        {
            return;
        }

        _saving = underway;
        ShowTheSteps();
    }

    private void ShowTheSteps() => SavingSteps = _saving is not { } underway
        ? []
        : [.. Enum.GetValues<SavingWork>().Select(step => new SavingStep(
            step == SavingWork.LettingTheSourcesGo ? "Recorder_LettingBothSourcesGo".GetLocalized() : "Recorder_SavingTheAudioOfBothChannels".GetLocalized(),
            step < underway,
            step == underway))];

    private void FillThePickers()
    {
        Others.Describe("Recorder_TheOthersRole".GetLocalized(), "Recorder_WhatToRecordFromThisMachine".GetLocalized());
        Mine.Describe("Recorder_MyRole".GetLocalized(), "Recorder_Microphone".GetLocalized());
        FillTheMicrophones();
        FillTheSources();

        _filling = true;
        try
        {
            SpokenOptions = [.. Languages.Select(offered => offered.Name)];
            SpokenIndex = Array.FindIndex(Languages, offered => offered.Tag == _spoken);
        }
        finally
        {
            _filling = false;
        }
    }

    private void FillTheMicrophones() => Mine.Offer(
        [.. _microphones.Select(device => device.IsDefault ? "Common_TheDeviceWindowsUsesByDefault".GetLocalized(device.Name) : device.Name)],
        _microphone is null ? -1 : Array.FindIndex(_microphones, device => device.Id.Equals(_microphone.Id, StringComparison.OrdinalIgnoreCase)));

    private void FillTheSources() => Others.Offer(
        [.. _sources.Select(NameOf)],
        _source is null ? -1 : Array.IndexOf(_sources, _source));

    private string NameOf(RecorderSource source)
    {
        if (source.Follow is not { } program)
        {
            return "Recorder_EverythingThisMachinePlays".GetLocalized();
        }

        var title = _offered.FirstOrDefault(offered => offered.Process.Id == program.Id)?.Title ?? string.Empty;
        return title.Length == 0 ? program.Name : DisplayFormatter.Beside(program.Name, title);
    }

    private void ReadThePrograms()
    {
        if (Ask(_recorder.Programs, "Recorder_WindowsDidNotSayWhatIsPlaying".GetLocalized()) is not { } offered)
        {
            return;
        }

        _offered = [.. offered];
        _sources = [RecorderSource.TheWholeMachine, .. _offered.Select(program => RecorderSource.Following(program.Process))];
    }

    private void DropASourceThatIsGone()
    {
        if (_source is { } chosen && !_sources.Contains(chosen))
        {
            _source = null;
        }
    }

    private T? Ask<T>(Func<T> machine, string unanswered)
        where T : class
    {
        try
        {
            return machine();
        }
        catch (AudioCaptureException wouldNotSay)
        {
            Report(unanswered, wouldNotSay.Message);
            return null;
        }
    }

    partial void OnHasTheRoomChanged(bool value) => Refresh();

    partial void OnIsInAMeetingChanged(bool value) => _session.IsRecording = value;

    partial void OnSavingMeetingChanged(Guid? value) => _messenger.Send(new SavingMeetingChanged(value));

    partial void OnIsWindowActiveChanged(bool value) => ListenAsAsked();

    partial void OnSpokenIndexChanged(int value)
    {
        if (!_filling && value >= 0)
        {
            _spoken = Languages[value].Tag;
            Refresh();
        }
    }

    private void OnMicrophoneChosen(int chosen)
    {
        if (chosen >= _microphones.Length)
        {
            return;
        }

        if (IsChoosing)
        {
            _microphone = _microphones[chosen];
            Keep(() => _recorder.Keep(_microphone));
            Refresh();
        }
        else if (CanChangeTheMicrophone)
        {
            _ = ChangeTheMicrophoneToAsync(_microphones[chosen]);
        }
    }

    private void OnSourceChosen(int chosen)
    {
        if (chosen >= _sources.Length)
        {
            return;
        }

        if (IsChoosing)
        {
            _source = _sources[chosen];
            Keep(() => _recorder.Keep(_source));
            Refresh();
        }
        else if (CanChangeTheSource)
        {
            _ = ChangeTheSourceToAsync(_sources[chosen]);
        }
    }

    private void OnSourcesOpened()
    {
        if (IsChoosing)
        {
            ReadThePrograms();
            var before = _source;
            DropASourceThatIsGone();
            WithTheDefaults();
            FillTheSources();

            if (before != _source)
            {
                Refresh();
            }
        }
        else if (IsRecording)
        {
            ReadThePrograms();

            if (_source is { IsTheWholeMachine: false } following && !_sources.Contains(following))
            {
                _sources = [.. _sources, following];
            }

            FillTheSources();
        }
    }

    private void OnMicrophonesOpened()
    {
        if (!IsChoosing)
        {
            return;
        }

        LookAtTheMicrophonesAgain();
        FillTheMicrophones();
        Refresh();
    }

    // Windows fires several notifications for one headset going in; they collapse into one look.
    private void OnTheDevicesChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _lookQueued, 1) == 0)
        {
            _dispatcher.TryEnqueue(LookAtTheDevicesAgain);
        }
    }

    private void LookAtTheDevicesAgain()
    {
        Interlocked.Exchange(ref _lookQueued, 0);

        if (_closed || !IsChoosing)
        {
            return;
        }

        LookAtTheMicrophonesAgain();
        FillThePickers();

        if (_listening is null)
        {
            _listeningTo = null;
        }

        Refresh();
    }

    private void LookAtTheMicrophonesAgain()
    {
        if (Ask(_recorder.Microphones, "Recorder_WindowsDidNotSayWhatMicrophonesThereAre".GetLocalized()) is not { } microphones)
        {
            return;
        }

        _microphones = [.. microphones];

        if (_microphone is { } chosen)
        {
            _microphone = _microphones.FirstOrDefault(offered => offered.Id.Equals(chosen.Id, StringComparison.OrdinalIgnoreCase));

            if (_microphone is null)
            {
                Report("Recorder_TheMicrophoneChosenIsNoLongerThere".GetLocalized());
            }
        }

        WithTheDefaults();
    }

    // Starts a meeting: channel 0 records the loopback (the whole machine or the program followed),
    // channel 1 the microphone. The preview lets both devices go before the recording opens them.
    [RelayCommand]
    private Task RecordAsync() => _guard.RunAsync(async () =>
    {
        if (!IsChoosing || !IsSettled)
        {
            return;
        }

        if (_source is { Follow: { } program })
        {
            var running = Ask(_recorder.Running, "Recorder_WindowsDidNotSayWhatIsPlaying".GetLocalized()) ?? [];

            if (!running.Contains(program))
            {
                ReadThePrograms();
                _source = null;
                WithTheDefaults();
                FillThePickers();
                Report("Recorder_ThatProgramIsNoLongerRunning".GetLocalized());
                Refresh();
                return;
            }
        }

        _nothingCame = _wentAway = _taken = _openingAnotherProgram = _changingTheMicrophone = false;
        _channels = [];
        Others.Forget();
        Mine.Forget();
        _starting = true;
        Refresh();

        try
        {
            await _listeningWork;
            await _recorder.StartAsync(_spoken!, _microphone!, _source!.Follow);

            if (_closed)
            {
                _recorder.Dispose();
                return;
            }

            _watch.Start();
            _meters.Start();
            ReadTheDevices();
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Report("Recorder_TheRecordingCouldNotStart".GetLocalized(), refused.Message);
        }
        finally
        {
            _starting = false;

            if (!_closed)
            {
                Refresh();
            }
        }
    });

    [RelayCommand]
    private void PauseOrResume()
    {
        if (!IsRecording)
        {
            return;
        }

        try
        {
            if (IsPaused)
            {
                Recording!.Resume();
            }
            else
            {
                Recording!.Pause();
            }
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Report("Recorder_ThePauseCouldNotBeChanged".GetLocalized(), refused.Message);
        }

        Refresh();
    }

    // Stops and saves both channels into the meeting, minutes of work for a long one; the list shows
    // the meeting as being saved until it is done. Whatever fails, the spool stays as it was and the
    // recorder goes back to choosing.
    [RelayCommand]
    private Task StopAsync() => _guard.RunAsync(async () =>
    {
        if (!IsRecording)
        {
            return;
        }

        _watch.Stop();
        _meters.Stop();
        _finishing = true;
        SavingMeeting = Recording!.MeetingId;
        Refresh();

        try
        {
            await _recorder.StopAsync(new Progress<SavingWork>(ShowTheSave));
        }
        catch (Exception broke) when (ScreenFailures.Reportable(broke))
        {
            Report("Recorder_TheMeetingCouldNotBeMade".GetLocalized(), broke.Message);
        }
        finally
        {
            _finishing = false;
            _saving = null;
            _changingTheMicrophone = false;
            _openingAnotherProgram = false;
            ReadThePrograms();
            DropASourceThatIsGone();
            WithTheDefaults();

            if (!_closed)
            {
                LookAtTheMicrophonesAgain();
                FillThePickers();
                Refresh();
            }

            SavingMeeting = null;
        }
    }, "Recorder_TheMeetingWasNotSavedButNothingIsLost".GetLocalized());

    [RelayCommand]
    private Task RecordTheWholeMachineAsync() => _guard.RunAsync(async () =>
    {
        if (!CanRecordTheWholeMachine)
        {
            return;
        }

        _taken = true;
        Refresh();

        try
        {
            await Task.Run(Recording!.RecordWholeMachine);
            _source = RecorderSource.TheWholeMachine;
            Keep(() => _recorder.Keep(_source));
            _nothingCame = _wentAway = false;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Report("Recorder_TheWholeMachineCouldNotBeRecorded".GetLocalized(), refused.Message);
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
    });

    [RelayCommand]
    private void ChooseAnotherProgram()
    {
        if (CanChooseAnotherProgram)
        {
            Others.IsOpen = true;
        }
    }

    private async Task ChangeTheSourceToAsync(RecorderSource source)
    {
        if (Recording is not { } recording)
        {
            return;
        }

        try
        {
            if (source.Follow is { } program)
            {
                if (Ask(_recorder.Running, "Recorder_WindowsDidNotSayWhatIsPlaying".GetLocalized()) is not { } running)
                {
                    return;
                }

                if (!running.Contains(program))
                {
                    Report("Recorder_ThatProgramStoppedBeforeTheOthersMoved".GetLocalized(program.Name));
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
                    recording.FollowProgram(program);
                }
                else
                {
                    recording.RecordWholeMachine();
                }
            });

            _source = source;
            Keep(() => _recorder.Keep(source));
            _nothingCame = _wentAway = false;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Report(
                    source.Follow is { } program
                        ? "Recorder_AnotherProgramCouldNotBeFollowed".GetLocalized(program.Name)
                        : "Recorder_TheWholeMachineCouldNotBeRecorded".GetLocalized(),
                    refused.Message);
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

    private async Task ChangeTheMicrophoneToAsync(AudioDevice microphone)
    {
        if (Recording is not { } recording)
        {
            return;
        }

        _changingTheMicrophone = true;
        Refresh();

        try
        {
            await Task.Run(() => recording.RecordFrom(microphone));
            _microphone = microphone;
            Keep(() => _recorder.Keep(microphone));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Report("Recorder_TheMicrophoneCouldNotBeChanged".GetLocalized(), refused.Message);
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

    [RelayCommand]
    private Task TryTheMicrophoneAgainAsync() => _guard.RunAsync(async () =>
    {
        if (!CanTryTheMicrophoneAgain)
        {
            return;
        }

        _openingTheMicrophoneAgain = true;
        Refresh();

        try
        {
            await Task.Run(Recording!.ReopenMicrophone);

            if (!_closed)
            {
                _notifications.Success("Recorder_TheMicrophoneIsRecordingAgain".GetLocalized());
            }
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (!_closed)
            {
                Report("Recorder_TheMicrophoneCouldNotBeOpenedAgain".GetLocalized(), refused.Message);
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
    });

    private void OnWatch()
    {
        if (!IsRecording)
        {
            return;
        }

        if (!_wentAway && !_openingAnotherProgram && Recording!.HasProgramExited())
        {
            _wentAway = true;
            Refresh();
        }
        else if (!_nothingCame && !_openingAnotherProgram && !IsPaused && Recording!.IsProgramSilent())
        {
            _nothingCame = true;
            Refresh();
        }
        else
        {
            ShowTheClock();
        }
    }

    private void TickTheMeters()
    {
        if (_starting || _finishing)
        {
            return;
        }

        if (Recording is null && _listening is { AnySourceEnded: true })
        {
            ListenTo(null);
        }
        else
        {
            ReadTheDevices();
        }

        ShowTheMeters();
    }

    private void ReadTheDevices()
    {
        if (Recording is { } recording)
        {
            _channels = ChannelReading.ReadFrom(recording);
        }
        else if (_listening is { } listening)
        {
            _channels = listening.Read();
        }
    }

    // The meters listen before a meeting only while the window is in front: one left behind another
    // does not hold two devices open for nobody.
    private void ListenAsAsked()
    {
        var wanted = !_closed && IsWindowActive && IsChoosing && HasTheRoom && (_microphone is not null || _source is not null);
        ListenTo(wanted ? (_microphone, _source) : null);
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

        if (pair is null)
        {
            _meters.Stop();
        }

        _listeningWork = OpenWhatIsAskedAsync(_listeningWork, before, pair, asked);
    }

    // One after another: two process loopbacks at once are not assumed to work, so the one let go of
    // is gone before the next opens.
    private async Task OpenWhatIsAskedAsync(
        Task previous, SourcePreview? letGo, (AudioDevice? Microphone, RecorderSource? Source)? pair, int asked)
    {
        try
        {
            await previous;

            SourcePreview? opened = null;

            await Task.Run(() =>
            {
                letGo?.Dispose();

                if (pair is { } wanted && asked == Volatile.Read(ref _listeningAsked))
                {
                    opened = _recorder.Listen(wanted.Microphone, wanted.Source);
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
            Others.Forget();
            Mine.Forget();
            _meters.Start();

            var refused = string.Join(Environment.NewLine, opened.Refused);

            if (refused.Length > 0 && refused != _lastRefusedToListen)
            {
                Report("Recorder_TheSourcesCouldNotBeListenedTo".GetLocalized(), refused);
            }

            _lastRefusedToListen = refused;
        }
        catch (Exception refused)
        {
            if (!_closed)
            {
                Report("Recorder_TheSourcesCouldNotBeListenedTo".GetLocalized(), refused.Message);
            }
        }
    }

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
                Report("Recorder_TheSourcesWereNotKept".GetLocalized());
            }
        }
    }

    private void Report(string line, string? why = null) => _notifications.Error(why is null ? line : line + Environment.NewLine + why);

    public void Dispose()
    {
        _closed = true;
        _messenger.UnregisterAll(this);
        _watch.Stop();
        _meters.Stop();
        ListenTo(null);
        _devices?.Dispose();

        if (!_starting && !_finishing)
        {
            _recorder.Dispose();
        }
    }
}
