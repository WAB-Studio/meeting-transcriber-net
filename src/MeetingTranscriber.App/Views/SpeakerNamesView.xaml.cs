using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class SpeakerNamesView : UserControl
{
    private static readonly TimeSpan HowOftenAClipIsChecked = TimeSpan.FromMilliseconds(100);

    private readonly DispatcherTimer _clipWatch = new() { Interval = HowOftenAClipIsChecked };

    private CorpusFolder? _corpus;
    private UiLanguage _language;

    private Guid? _meeting;

    private VoicesAsHeard? _read;

    private IReadOnlyList<Turn>? _turns;

    private readonly Dictionary<string, Guid?> _draft = new(StringComparer.Ordinal);

    private readonly ScreenStatus _status = new();

    private readonly ScreenStatus _noAudio = new();

    private Playback? _playing;

    private string? _playingLabel;

    private HeardAlone? _playingClip;

    private bool _drawing;

    public SpeakerNamesView()
    {
        InitializeComponent();
        _clipWatch.Tick += OnClipWatch;
    }

    public event EventHandler<Guid>? Named;

    public event EventHandler? Left;

    public event EventHandler<CorrectionRequest>? CorrectWords;

    public bool IsOpen => _meeting is not null;

    public void Open(CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The screen that names voices already has a corpus.");
        }

        _corpus = corpus;
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();

        if (_meeting is not null)
        {
            Render();
        }
    }

    public void Show(Guid meetingId)
    {
        _meeting = meetingId;
        Draw();
    }

    public void Close()
    {
        CorrectionPill.Dismiss();
        _meeting = null;
        _read = null;
        _turns = null;
        _draft.Clear();
        _status.Nothing();
        _noAudio.Nothing();
        StopClip();

        TheVoices.Children.Clear();
        WhichMeetingText.Text = string.Empty;
        StatusText.Text = string.Empty;
        StatusText.Visibility = Visibility.Collapsed;
        NoAudioText.Text = string.Empty;
        NoAudioText.Visibility = Visibility.Collapsed;
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException(
            "The screen that names voices was never given a corpus, so it has no meeting to show.");

    private Style Chrome(string named) => (Style)Root.Resources[named];

    private void Draw()
    {
        _read = null;
        _turns = null;
        _draft.Clear();
        _status.Nothing();
        _noAudio.Nothing();
        StopClip();

        if (_meeting is not { } meetingId)
        {
            Render();
            return;
        }

        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
        }
        else
        {
            try
            {
                using var context = CorpusDatabase.Open(folder);
                ReadTheVoices(context, meetingId);
            }
            catch (MeetingStageException gone)
            {
                _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
            }
        }

        if (_read is { } read)
        {
            foreach (var voice in read.Voices.Voices.Where(voice => !voice.SettledByTheRecording))
            {
                _draft[voice.Label] = voice.PersonId;
            }

            OpenTheClips(read);
        }

        Render();
    }

    private void ReadTheVoices(CorpusDbContext context, Guid meetingId)
    {
        _read = new MeetingVoices(context, TimeProvider.System).Of(meetingId);
        _turns = _read.Voices.Voices.Count > 0 ? MeetingRenderer.AsRead(context, meetingId) : null;
    }

    private string QuotedWords(Voice voice) =>
        _turns?.FirstOrDefault(turn => turn.Ordinal == voice.Quoted.Ordinal)?.Text ?? voice.Quoted.Text;

    public void ReadTheQuotationsAgain()
    {
        if (_meeting is not { } meetingId || _read is null || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            _turns = MeetingRenderer.AsRead(context, meetingId);
        }
        catch (MeetingStageException gone)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
        }

        Render();
    }

    private void OpenTheClips(VoicesAsHeard read)
    {
        if (read.TheRecording is not RecordedAudio.Playable || read.Audio is not { } file)
        {
            _noAudio.Says(UiTexts.ThisMeetingHasNoAudioToListenTo);
            return;
        }

        try
        {
            _playing = Playback.Of(file);
        }
        catch (Exception wont) when (ScreenFailures.Reportable(wont))
        {
            _noAudio.Says(UiTexts.ThisMeetingWillNotPlay, wont.Message);
        }
    }

    private void Changed()
    {
        _status.Nothing();
        Render();
    }

    private void Render()
    {
        _drawing = true;

        try
        {
            TheVoices.Children.Clear();
            ShowTheStatus();
            ShowNoAudio();

            if (_read is not { } read)
            {
                WhichMeetingText.Text = string.Empty;
                SaveVoicesButton.IsEnabled = false;
                return;
            }

            WhichMeetingText.Text = DisplayFormatter.Which(read.Meeting);

            var voices = read.Voices.Voices;
            SaveVoicesButton.IsEnabled = voices.Count > 0;

            for (var position = 0; position < voices.Count; position++)
            {
                TheVoices.Children.Add(ACard(read, voices[position], position));
            }
        }
        finally
        {
            _drawing = false;
        }
    }

    private UIElement ACard(VoicesAsHeard read, Voice voice, int position)
    {
        var settled = voice.SettledByTheRecording;
        var standing = settled ? voice.PersonId : _draft[voice.Label];
        var unnamed = !settled && standing is null;

        var card = new Border { Style = unnamed ? Chrome("VoiceCardUnnamed") : Chrome("VoiceCard") };

        var layout = new Grid { ColumnSpacing = 16 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 6 };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

        heading.Children.Add(new TextBlock
        {
            Text = VoiceFormatter.Handle(voice, _language),
            Style = Chrome("VoiceHeading"),
        });

        if (voice.IsTheMicrophonesOwn)
        {
            heading.Children.Add(new Border
            {
                Style = Chrome("OnlyOneVoiceTag"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = In(UiTexts.OnlyOneVoice), Style = Chrome("OnlyOneVoiceTagSays") },
            });
        }

        left.Children.Add(heading);
        left.Children.Add(new TextBlock
        {
            Text = VoiceFormatter.TurnsSaid(voice.TurnsSaid, _language),
            Style = Chrome("VoiceData"),
        });

        var quoted = new TextBlock { Text = QuotedWords(voice), Style = Chrome("VoiceQuoted") };
        CorrectionPill.OfferOver(
            quoted,
            Chrome("TheSelectionsPress"),
            In(UiTexts.CorrectThisWord),
            words => AskToCorrect(read.Meeting.Id, words));
        left.Children.Add(quoted);

        if (ClipRow(read, voice, position) is { } clip)
        {
            left.Children.Add(clip);
        }

        Grid.SetColumn(left, 0);
        layout.Children.Add(left);

        var right = settled ? SettledName(voice) : APickerAndItsCorrection(read, voice, standing, position);
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);

        card.Child = layout;
        return card;
    }

    private UIElement? ClipRow(VoicesAsHeard read, Voice voice, int position)
    {
        if (voice.SettledByTheRecording || read.TheRecording is not RecordedAudio.Playable)
        {
            return null;
        }

        if (voice.Alone is not { } stretch)
        {
            return new TextBlock { Text = In(UiTexts.NeverHeardAlone), Style = Chrome("NeverHeardAloneSays") };
        }

        if (_playing is not { } playing)
        {
            return null;
        }

        var main = ClipLine(voice, stretch, $"clip-{position}", playing);

        if (voice.OtherStretches.Count == 0)
        {
            return main;
        }

        var rows = new StackPanel { Spacing = 4 };
        rows.Children.Add(main);
        rows.Children.Add(new TextBlock { Text = In(UiTexts.OtherStretches), Style = Chrome("OtherStretchesSay") });

        for (var n = 0; n < voice.OtherStretches.Count; n++)
        {
            rows.Children.Add(ClipLine(voice, voice.OtherStretches[n], $"clip-{position}-{n + 1}", playing));
        }

        return rows;
    }

    private StackPanel ClipLine(Voice voice, HeardAlone clip, string automationId, Playback playing)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var isPlayingThis = _playingLabel == voice.Label && _playingClip == clip && playing.IsPlaying;

        var button = new Button
        {
            Content = In(isPlayingThis ? UiTexts.Pause : UiTexts.Play),
            Style = Chrome("ClipButton"),
        };

        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += (_, _) => OnClipToggle(voice, clip);

        row.Children.Add(button);
        row.Children.Add(new TextBlock
        {
            Text = DisplayFormatter.Between(clip.From, clip.To),
            Style = Chrome("ClipRange"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        return row;
    }

    private FrameworkElement SettledName(Voice voice) => new Border
    {
        Style = Chrome("TheirName"),
        VerticalAlignment = VerticalAlignment.Top,
        Child = new TextBlock { Text = voice.PersonName, Style = Chrome("TheirNameSays") },
    };

    private FrameworkElement APickerAndItsCorrection(VoicesAsHeard read, Voice voice, Guid? standing, int position)
    {
        var picker = APicker(read, voice, standing, position);

        if (standing is not { } standingId
            || read.Everybody.FirstOrDefault(person => person.Id == standingId) is not { } them)
        {
            return picker;
        }

        var correct = new Button
        {
            Content = In(UiTexts.CorrectThisName),
            Style = Chrome("CorrectTheirName"),
            VerticalAlignment = VerticalAlignment.Top,
        };

        AutomationProperties.SetAutomationId(correct, $"correct-{position}");
        correct.Click += (_, _) => _ = AskWhoTheyAre(read, voice, them);

        var both = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        both.Children.Add(picker);
        both.Children.Add(correct);
        return both;
    }

    private DropDown APicker(VoicesAsHeard read, Voice voice, Guid? standing, int position)
    {
        var extras = new List<(UiText Words, Action Chose)>
        {
            (UiTexts.NameANewOne, () => _ = AskWhoTheyAre(read, voice, correcting: null)),
        };

        var picker = DropDownBuilder.Build(
            In,
            Chrome("Picker"),
            [.. read.Everybody.Select(person => (person.Id, person.DisplayName))],
            standing,
            chosen => ChoseSomebody(voice.Label, chosen),
            extras,
            UiTexts.ChooseSomebody,
            VoiceFormatter.Handle(voice, _language),
            $"voice-{position}",
            () => _drawing);

        picker.VerticalAlignment = VerticalAlignment.Top;
        return picker;
    }

    private void ChoseSomebody(string label, Guid? person)
    {
        _draft[label] = person;
        Changed();
    }

    private async Task AskWhoTheyAre(VoicesAsHeard read, Voice voice, Person? correcting)
    {
        var openedOver = new OpenedOver(
            read.Meeting.Id,
            [.. _draft.Values.Where(person => person is not null).Select(person => person!.Value)],
            [],
            new HashSet<Guid>());

        var made = await AskingWhoTheyAre.AskAsync(
            Corpus(), openedOver, _language, Root.XamlRoot, read.Organizations, correcting);

        if (_meeting != read.Meeting.Id)
        {
            return;
        }

        ReadThePeopleAgain(read.Meeting.Id);

        if (made is { } id)
        {
            _draft[voice.Label] = id;
        }

        Render();
    }

    private void AskToCorrect(Guid meeting, string words)
    {
        CorrectionPill.Dismiss();
        StopClip();
        Render();
        CorrectWords?.Invoke(this, new CorrectionRequest(meeting, words));
    }

    private void ReadThePeopleAgain(Guid meetingId)
    {
        if (_meeting != meetingId || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            ReadTheVoices(context, meetingId);
        }
        catch (MeetingStageException gone)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
        }
    }

    private void ShowTheStatus()
    {
        StatusText.Text = _status.In(_language);
        StatusText.Visibility = _status.IsSaying ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowNoAudio()
    {
        NoAudioText.Text = _noAudio.In(_language);
        NoAudioText.Visibility = _noAudio.IsSaying ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnClipToggle(Voice voice, HeardAlone clip)
    {
        if (_playing is not { } playing)
        {
            return;
        }

        if (_playingLabel == voice.Label && _playingClip == clip && playing.IsPlaying)
        {
            playing.Pause();
            _clipWatch.Stop();
            Render();
            return;
        }

        _playingLabel = voice.Label;
        _playingClip = clip;
        playing.Seek(clip.From);
        playing.Play();
        _clipWatch.Start();
        Render();
    }

    private void OnClipWatch(object? sender, object e)
    {
        if (_playing is not { } playing || _playingClip is not { } clip)
        {
            _clipWatch.Stop();
            return;
        }

        if (playing.WhatStoppedIt is { } broke)
        {
            StopClip();
            _noAudio.Says(UiTexts.ThisMeetingWillNotPlay, broke.Message);
            Render();
            return;
        }

        if (!playing.IsPlaying || playing.At >= clip.To)
        {
            playing.Pause();
            _clipWatch.Stop();
            Render();
        }
    }

    private void StopClip()
    {
        _clipWatch.Stop();
        _playing?.Dispose();
        _playing = null;
        _playingLabel = null;
        _playingClip = null;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        StopClip();

        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        var answers = _draft.Select(entry => new VoiceAnswer(entry.Key, entry.Value)).ToArray();

        try
        {
            NamingTheVoices.Save(folder, meeting, answers, TimeProvider.System);
        }
        catch (MeetingStageException gone)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            Render();
            return;
        }
        catch (ArgumentException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
            Render();
            return;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
            Render();
            return;
        }

        Close();
        Named?.Invoke(this, meeting);
    }

    public void GoBack()
    {
        Close();
        Left?.Invoke(this, EventArgs.Empty);
    }

    private void OnLeave(object sender, RoutedEventArgs e) => GoBack();
}
