using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class VoiceClip(HeardAlone stretch, string play, string pause, Action<VoiceClip> toggle) : ObservableObject
{
    public HeardAlone Stretch { get; } = stretch;

    public string Range { get; } = DisplayFormatter.Between(stretch.From, stretch.To);

    public string Press => IsPlaying ? pause : play;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Press))]
    public partial bool IsPlaying { get; set; }

    [RelayCommand]
    private void Toggle() => toggle(this);
}

public sealed partial class VoiceCard : ObservableObject
{
    private readonly IReadOnlyList<Person> _everybody;
    private readonly Action<VoiceCard, Guid?> _chose;
    private readonly Func<VoiceCard, Person?, Task> _ask;
    private readonly bool _building;

    public VoiceCard(
        Voice voice,
        string handle,
        string turnsSaid,
        string quoted,
        IReadOnlyList<string> choices,
        IReadOnlyList<Person> everybody,
        Guid? standing,
        IReadOnlyList<VoiceClip> clips,
        IReadOnlyList<VoiceClip> otherClips,
        bool neverHeardAlone,
        Action<VoiceCard, Guid?> chose,
        Func<VoiceCard, Person?, Task> ask,
        Action<string> correctWords)
    {
        Label = voice.Label;
        IsTheMicrophonesOwn = voice.IsTheMicrophonesOwn;
        IsSettled = voice.SettledByTheRecording;
        SettledName = voice.PersonName;
        Handle = handle;
        TurnsSaid = turnsSaid;
        Quoted = quoted;
        Choices = choices;
        Clips = clips;
        OtherClips = otherClips;
        NeverHeardAlone = neverHeardAlone;
        CorrectWordsCommand = new RelayCommand<string>(words => correctWords(words!));
        _everybody = everybody;
        _chose = chose;
        _ask = ask;

        _building = true;
        var at = everybody.Select(person => person.Id).ToList().IndexOf(standing ?? Guid.Empty);
        Chosen = at < 0 ? -1 : at + 1;
        _building = false;
    }

    public string Label { get; }

    public bool IsTheMicrophonesOwn { get; }

    public bool IsSettled { get; }

    public bool IsOpen => !IsSettled;

    public string? SettledName { get; }

    public string Handle { get; }

    public string TurnsSaid { get; }

    public string Quoted { get; }

    public IReadOnlyList<string> Choices { get; }

    public IReadOnlyList<VoiceClip> Clips { get; }

    public IReadOnlyList<VoiceClip> OtherClips { get; }

    public bool HasOtherClips => OtherClips.Count > 0;

    public bool NeverHeardAlone { get; }

    public IRelayCommand<string> CorrectWordsCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnnamed), nameof(CanCorrectName))]
    public partial int Chosen { get; set; }

    public bool IsUnnamed => !IsSettled && Standing is null;

    public bool CanCorrectName => IsOpen && Standing is not null;

    private Person? Standing => Chosen >= 1 && Chosen <= _everybody.Count ? _everybody[Chosen - 1] : null;

    partial void OnChosenChanged(int value)
    {
        if (_building || value < 0)
        {
            return;
        }

        if (value > _everybody.Count)
        {
            _ = _ask(this, null);
            return;
        }

        _chose(this, Standing?.Id);
    }

    [RelayCommand]
    private Task CorrectName() => _ask(this, Standing);
}

public sealed partial class SpeakerNamesViewModel(AppSession session, NamingTheVoices naming, INavigationService navigation, IDialogService dialogs) : ObservableObject, INavigationAware
{
    private static readonly TimeSpan HowOftenAClipIsChecked = TimeSpan.FromMilliseconds(100);

    private readonly Dictionary<string, Guid?> _draft = new(StringComparer.Ordinal);
    private Guid? _meeting;
    private VoicesAsHeard? _heard;
    private Playback? _playing;
    private VoiceClip? _current;

    public ObservableCollection<VoiceCard> Voices { get; } = [];

    [ObservableProperty]
    public partial string? WhichMeeting { get; private set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    public partial string? NoAudio { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool HasVoices { get; private set; }

    public void OnNavigatedTo(object? parameter)
    {
        if (parameter is Guid meeting && meeting != _meeting)
        {
            _meeting = meeting;
            _draft.Clear();
            Status = null;
        }

        Refresh();
    }

    public void OnNavigatedFrom(bool goingBack)
    {
        if (!goingBack)
        {
            StopClip();
            return;
        }

        _meeting = null;
        _heard = null;
        _draft.Clear();
        StopClip();
        Voices.Clear();
        Status = null;
        NoAudio = null;
        WhichMeeting = null;
        HasVoices = false;
    }

    public void Refresh()
    {
        StopClip();
        Voices.Clear();
        NoAudio = null;
        HasVoices = false;

        if (_meeting is not { } meeting)
        {
            return;
        }

        if (session.Corpus?.Folder is not { } folder)
        {
            Status = session.Text(UiTexts.TheCorpusCouldNotBeOpened, session.Corpus?.Path);
            return;
        }

        VoicesToName read;
        try
        {
            read = naming.Read(folder, meeting);
        }
        catch (Exception unreadable) when (unreadable is MeetingStageException || ScreenFailures.Reportable(unreadable))
        {
            Status = unreadable is MeetingStageException
                ? session.Text(UiTexts.ThatIsNoLongerHowItWas, unreadable.Message)
                : session.Text(UiTexts.ThatDidNotGoThrough, unreadable.Message);
            return;
        }

        var heard = _heard = read.Heard;
        WhichMeeting = DisplayFormatter.Which(heard.Meeting);
        OpenTheClips(heard);

        string[] choices =
        [
            session.Text(UiTexts.NoneOfThese),
            .. heard.Everybody.Select(person => person.DisplayName),
            session.Text(UiTexts.NameANewOne),
        ];

        foreach (var voice in heard.Voices.Voices)
        {
            if (!voice.SettledByTheRecording)
            {
                _draft.TryAdd(voice.Label, voice.PersonId);
            }

            var playable = !voice.SettledByTheRecording && heard.TheRecording is RecordedAudio.Playable;
            var clips = playable && _playing is not null && voice.Alone is { } alone ? [Clip(alone)] : Array.Empty<VoiceClip>();

            Voices.Add(new VoiceCard(
                voice,
                VoiceFormatter.Handle(voice, session.Language),
                VoiceFormatter.TurnsSaid(voice.TurnsSaid, session.Language),
                read.Quoted[voice.Label],
                choices,
                heard.Everybody,
                voice.SettledByTheRecording ? voice.PersonId : _draft[voice.Label],
                clips,
                clips.Length > 0 ? [.. voice.OtherStretches.Select(Clip)] : [],
                playable && voice.Alone is null,
                Chose,
                AskAsync,
                words => CorrectWords(heard.Meeting.Id, words)));
        }

        HasVoices = Voices.Count > 0;
    }

    private VoiceClip Clip(HeardAlone stretch) =>
        new(stretch, session.Text(UiTexts.Play), session.Text(UiTexts.Pause), Toggle);

    private void OpenTheClips(VoicesAsHeard heard)
    {
        if (heard.TheRecording is not RecordedAudio.Playable || heard.Audio is not { } file)
        {
            NoAudio = session.Text(UiTexts.ThisMeetingHasNoAudioToListenTo);
            return;
        }

        try
        {
            _playing = Playback.Of(file);
        }
        catch (Exception wont) when (ScreenFailures.Reportable(wont))
        {
            NoAudio = session.Text(UiTexts.ThisMeetingWillNotPlay, wont.Message);
        }
    }

    private void Chose(VoiceCard card, Guid? person)
    {
        _draft[card.Label] = person;
        Status = null;
    }

    private async Task AskAsync(VoiceCard card, Person? correcting)
    {
        if (_heard is not { } heard)
        {
            return;
        }

        var meeting = heard.Meeting.Id;
        var openedOver = new OpenedOver(meeting, [.. _draft.Values.OfType<Guid>()], [], new HashSet<Guid>());
        var made = await dialogs.AskWhoAsync(openedOver, heard.Organizations, correcting);

        if (_meeting != meeting)
        {
            return;
        }

        if (made is { } id)
        {
            _draft[card.Label] = id;
        }

        Refresh();
    }

    private void CorrectWords(Guid meeting, string words)
    {
        StopClip();
        navigation.NavigateTo<CorrectionsViewModel>(new CorrectionTarget(meeting, words));
    }

    private async void Toggle(VoiceClip clip)
    {
        if (_playing is not { } playing)
        {
            return;
        }

        if (_current == clip && playing.IsPlaying)
        {
            playing.Pause();
            clip.IsPlaying = false;
            _current = null;
            return;
        }

        _current?.IsPlaying = false;
        _current = clip;
        playing.Seek(clip.Stretch.From);
        playing.Play();
        clip.IsPlaying = true;

        using var timer = new PeriodicTimer(HowOftenAClipIsChecked);
        while (await timer.WaitForNextTickAsync() && _current == clip && _playing == playing)
        {
            if (playing.WhatStoppedIt is { } broke)
            {
                StopClip();
                NoAudio = session.Text(UiTexts.ThisMeetingWillNotPlay, broke.Message);
                return;
            }

            if (!playing.IsPlaying || playing.At >= clip.Stretch.To)
            {
                playing.Pause();
                clip.IsPlaying = false;
                _current = null;
                return;
            }
        }
    }

    private void StopClip()
    {
        _current?.IsPlaying = false;
        _current = null;
        _playing?.Dispose();
        _playing = null;
    }

    [RelayCommand(CanExecute = nameof(HasVoices))]
    private void Save()
    {
        StopClip();

        if (_meeting is not { } meeting || session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            naming.Save(folder, meeting, [.. _draft.Select(entry => new VoiceAnswer(entry.Key, entry.Value))]);
        }
        catch (Exception refused) when (refused is MeetingStageException or ArgumentException)
        {
            Status = session.Text(UiTexts.ThatIsNoLongerHowItWas, refused.Message);
            return;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
            return;
        }

        navigation.GoBack();
    }

    [RelayCommand]
    private void Leave() => navigation.GoBack();
}
