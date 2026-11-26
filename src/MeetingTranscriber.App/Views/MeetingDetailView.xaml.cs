using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using Windows.System;

using Duration = MeetingTranscriber.Domain.Time.Duration;

namespace MeetingTranscriber.App.Views;

public sealed partial class MeetingDetailView : UserControl
{
    private static readonly TimeSpan HowOftenTheTrackIsRead = TimeSpan.FromMilliseconds(250);

    private const double HowWideAMarkIs = 2;

    private readonly DispatcherTimer _watch = new() { Interval = HowOftenTheTrackIsRead };

    private static readonly TimeSpan HowOftenTheWorkIsAsked = TimeSpan.FromSeconds(2);

    private readonly DispatcherTimer _workWatch = new() { Interval = HowOftenTheWorkIsAsked };

    private bool _askingTheWork;

    private CorpusFolder? _corpus;

    private UiLanguage _language;

    private Guid? _meeting;

    private MeetingAsRead? _read;

    private IReadOnlyList<(MeetingNodeRole Role, NodePath Path)>? _filing;

    private WhoIsWho? _voices;

    private WhatMayGo? _removable;

    private sealed record WhatMayGo(
        RemovalRefusal? Audio, RemovalRefusal? Transcript, RemovalRefusal? Whole);

    private Playback? _playing;

    private bool _movingTheTrack;

    private double _volumeBeforeMute = 100;
    private bool _pointerIsOverTheVolume;
    private bool _volumeIsBeingDragged;

    private IReadOnlyList<MarkedTurn>? _turns;

    private sealed record TranscriptLine(string Who, Duration At, string Text, IReadOnlyList<CorrectionMark> Marks);

    private sealed class LineFactory(Func<TranscriptLine, UIElement> build) : IElementFactory
    {
        public UIElement GetElement(ElementFactoryGetArgs args) => build((TranscriptLine)args.Data);

        public void RecycleElement(ElementFactoryRecycleArgs args)
        {
        }
    }

    private bool _renaming;

    private string _nameAsRead = string.Empty;

    private readonly ScreenStatus _status = new();

    public MeetingDetailView()
    {
        InitializeComponent();
        _watch.Tick += OnWatch;
        _workWatch.Tick += OnWorkWatch;
        TheTranscriptLines.ItemTemplate = new LineFactory(ATurn);

        VolumeSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnVolumePressed), true);
        VolumeSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnVolumeLetGo), true);
        VolumeSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnVolumeLetGo), true);
    }

    public event EventHandler? Left;

    public event EventHandler<Guid>? Classify;

    public event EventHandler<Guid>? NameTheVoices;

    public event EventHandler<CorrectionRequest>? CorrectWords;

    public event EventHandler<Guid>? NodeChosen;

    public bool IsShowingAMeeting => _meeting is not null;

    public void Open(CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The meeting screen already has a corpus.");
        }

        _corpus = corpus;
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();

        if (_meeting is not null)
        {
            Draw(theRecordingToo: false);
        }
    }

    public void Show(Guid meetingId)
    {
        StopPlaying();

        _meeting = meetingId;

        _nameAsRead = string.Empty;

        Draw(theRecordingToo: true);
    }

    public void ReadAgain() => Draw(theRecordingToo: false);

    public void Pause()
    {
        CorrectionPill.Dismiss();
        _watch.Stop();
        _workWatch.Stop();

        if (_playing is { IsPlaying: true } playing)
        {
            playing.Pause();
            ShowWhereItIs();
        }
    }

    private void Draw(bool theRecordingToo)
    {
        _read = null;
        _filing = null;
        _voices = null;
        _removable = null;
        _turns = null;
        _status.Nothing();

        if (_meeting is not { } meetingId)
        {
            Render(theRecordingToo);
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
                _read = new MeetingReading(context, TimeProvider.System).Of(meetingId);
                _filing = new MeetingClassificationRepository(context, TimeProvider.System).Filing(meetingId);
                _voices = new MeetingVoices(context, TimeProvider.System).Heard(meetingId);

                var removal = new MeetingRemoval(context, UtcTimestamp.From(DateTimeOffset.UtcNow));
                _removable = new WhatMayGo(
                    removal.WhyNot(meetingId, MeetingPart.Audio),
                    removal.WhyNot(meetingId, MeetingPart.Transcript),
                    removal.WhyNot(meetingId, MeetingPart.Whole));

                if (_read.Screen.ThereIsATranscription)
                {
                    _turns = MeetingRenderer.AsReadMarked(context, meetingId);
                }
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

        Render(theRecordingToo);
    }

    public void Close()
    {
        CorrectionPill.Dismiss();
        StopPlaying();
        _workWatch.Stop();
        _meeting = null;
        _read = null;
        _filing = null;
        _voices = null;
        _removable = null;
        _turns = null;
        _status.Nothing();
        TheMeetingItself.Visibility = Visibility.Collapsed;
        _nameAsRead = string.Empty;
        NameBox.Text = string.Empty;
        TitleText.Text = string.Empty;
        SwapToTheTitle();
        TheTranscriptLines.ItemsSource = null;
        TheTranscriptCard.Visibility = Visibility.Collapsed;
        WhoMadeWhat.Visibility = Visibility.Collapsed;
        SummaryFailedText.Visibility = Visibility.Collapsed;
        TheSections.Children.Clear();
        Presses.Children.Clear();
        TheSummaries.Children.Clear();
        TheSummariesCard.Visibility = Visibility.Collapsed;
        TheFiling.Children.Clear();
        TheVoices.Children.Clear();
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private static UiText Section(LeftKind kind) => kind switch
    {
        LeftKind.Decision => UiTexts.WhatWasDecided,
        LeftKind.Action => UiTexts.WhatIsLeftToDo,
        LeftKind.Question => UiTexts.WhatWasLeftUnresolved,
        _ => throw new InvalidOperationException($"This screen has no title for the section '{kind}'."),
    };

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException(
            "The meeting screen was never given a corpus, so it has no meetings to read.");

    private Style Chrome(string named) => (Style)Root.Resources[named];

    private void Render(bool theRecordingToo)
    {
        TheSections.Children.Clear();
        Presses.Children.Clear();
        TheSummaries.Children.Clear();
        TheSummariesCard.Visibility = Visibility.Collapsed;
        TheFiling.Children.Clear();
        TheVoices.Children.Clear();

        if (_read is not { } read)
        {
            _workWatch.Stop();
            NameBox.Text = string.Empty;
            NameBox.IsEnabled = false;
            RenameButton.IsEnabled = false;
            TitleText.Text = string.Empty;
            SwapToTheTitle();
            ShowTheDataLine();
            WhoMadeWhat.Visibility = Visibility.Collapsed;
            SummaryFailedText.Visibility = Visibility.Collapsed;
            TheTranscriptLines.ItemsSource = null;
            TheTranscriptCard.Visibility = Visibility.Collapsed;
            ClassifyButton.IsEnabled = false;
            WhoSpokeCard.Visibility = Visibility.Collapsed;
            WordsCard.Visibility = Visibility.Collapsed;
            TheMeetingItself.Visibility = Visibility.Collapsed;

            if (theRecordingToo)
            {
                ShowThePlayer(playable: false);
            }

            return;
        }

        _nameAsRead = read.Meeting.Title ?? string.Empty;
        NameBox.IsEnabled = read.Screen.TheNameMayBeTyped;
        RenameButton.IsEnabled = read.Screen.TheNameMayBeTyped;

        if (!_renaming)
        {
            NameBox.Text = _nameAsRead;
            SwapToTheTitle();
        }

        ShowTheDataLine();

        KeepAskingWhileWorkIsUnderWay(read.Screen.WorkIsUnderWay);

        WhoMadeWhatSection(read.Screen);
        SummariesSection(read.Screen);
        WhatWasLeft(read.Screen.Left);
        TheTranscriptSection();
        TheActOnOffer(read.Screen);
        WhatItWasAbout(read.Screen);
        WhoSpokeSection();
        WordsSection(read.Screen);
        TheMeetingItselfSection();

        if (theRecordingToo)
        {
            OpenTheRecording(read);
        }
        else
        {
            DrawTheMarks();
        }
    }

    private void ShowTheDataLine()
    {
        var when = _read is { } read ? DisplayFormatter.When(read.Meeting) : string.Empty;

        var status = _status.IsSaying
            ? _status.In(_language)
            : _read is { } drawn ? In(MeetingStatusFormatter.Status(drawn.Screen.Owed.Status)) : string.Empty;

        WhenText.Text = when.Length == 0 ? status
            : status.Length == 0 ? when
            : DisplayFormatter.Beside(when, status);
    }

    private void SwapToTheTitle()
    {
        _renaming = false;

        var named = _nameAsRead.Length > 0;
        TitleText.Text = named ? _nameAsRead : _read is null ? string.Empty : In(UiTexts.AMeetingNobodyHasNamed);
        TitleText.Style = Chrome(named ? "TheTitle" : "TheTitleNobodyNamed");

        NameBox.Visibility = Visibility.Collapsed;
        TitleText.Visibility = Visibility.Visible;
        RenameButton.Visibility = Visibility.Visible;
    }

    private void OnRename(object sender, RoutedEventArgs e)
    {
        if (_read is null)
        {
            return;
        }

        _renaming = true;
        NameBox.Text = _nameAsRead;
        TitleText.Visibility = Visibility.Collapsed;
        RenameButton.Visibility = Visibility.Collapsed;
        NameBox.Visibility = Visibility.Visible;
        NameBox.UpdateLayout();
        _ = NameBox.Focus(FocusState.Programmatic);
        NameBox.SelectAll();
    }

    private void WhoMadeWhatSection(MeetingScreen screen)
    {
        var wrote = screen.Left.Wrote;

        var transcribed = screen.ThereIsATranscription ? Visibility.Visible : Visibility.Collapsed;
        TranscribedLabel.Visibility = transcribed;
        TranscribedText.Visibility = transcribed;
        TranscribedText.Text = wrote is { Transcriber: { } who, TranscribedAt: { } when }
            ? DisplayFormatter.Beside(who, DisplayFormatter.At(when))
            : In(UiTexts.NotRecorded);

        var summarised = screen.ThereIsASummary ? Visibility.Visible : Visibility.Collapsed;
        SummarisedLabel.Visibility = summarised;
        SummarisedText.Visibility = summarised;
        SummarisedText.Text = wrote is { Summariser: { } model, SummarisedAt: { } then }
            ? DisplayFormatter.Beside(model, DisplayFormatter.At(then))
            : In(UiTexts.NotRecorded);

        WhoMadeWhat.Visibility = screen.ThereIsATranscription ? Visibility.Visible : Visibility.Collapsed;

        var failed = screen switch
        {
            { ThereIsASummary: false, WhyTheSummaryWasRefused: { } refusal } => RefusedText(refusal),
            { WhyTheLastSummaryFailed: JobFailure.ExtractionRefused, WhyTheSummaryWasRefused: { } refusedAgain } =>
                LastRefusedText(refusedAgain),
            { WhyTheLastSummaryFailed: { } failure } => In(MeetingStatusFormatter.Failed(failure)),
            _ => string.Empty,
        };

        SummaryFailedText.Text = failed;
        SummaryFailedText.Visibility = failed.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private string RefusedText(ExtractionRefusal refusal)
    {
        var condition = RefusedBecause(refusal.Condition).In(_language);

        return refusal.Statement is { } statement
            ? UiTexts.SummaryNotAcceptedOn.In(_language, condition, statement)
            : UiTexts.SummaryNotAccepted.In(_language, condition);
    }

    private string LastRefusedText(ExtractionRefusal refusal)
    {
        var condition = RefusedBecause(refusal.Condition).In(_language);

        return refusal.Statement is { } statement
            ? UiTexts.TheLastSummaryWasNotAcceptedOn.In(_language, condition, statement)
            : UiTexts.TheLastSummaryWasNotAccepted.In(_language, condition);
    }

    private void SummariesSection(MeetingScreen screen)
    {
        TheSummaries.Children.Clear();
        TheSummariesCard.Visibility = screen.ASummaryMayBeChosen ? Visibility.Visible : Visibility.Collapsed;

        if (!screen.ASummaryMayBeChosen)
        {
            return;
        }

        foreach (var given in screen.EverySummary)
        {
            var row = new RadioButton
            {
                Content = DisplayFormatter.Beside(given.WrittenBy, DisplayFormatter.At(given.AcceptedAt)),
                Style = Chrome("ASummaryOfThisMeeting"),
                GroupName = nameof(TheSummaries),
                IsChecked = given.IsShown,
            };

            row.Checked += (_, _) => ShowSummary(given);
            TheSummaries.Children.Add(row);
        }
    }

    private void ShowSummary(GivenSummary given)
    {
        if (given.IsShown || _meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            new MeetingReading(context, TimeProvider.System).ShowSummary(meeting, given.RunId);
        }
        catch (MeetingStageException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        AfterWriting();

        TheSummaries.Children.OfType<RadioButton>()
            .FirstOrDefault(row => row.IsChecked is true)?
            .Focus(FocusState.Keyboard);
    }

    private static UiText RefusedBecause(ExtractionCondition condition) => condition switch
    {
        ExtractionCondition.NotTheSchema => UiTexts.RefusedNotTheSchema,
        ExtractionCondition.InputNotAsPrepared => UiTexts.RefusedInputNotAsPrepared,
        ExtractionCondition.AnotherMeeting => UiTexts.RefusedAnotherMeeting,
        ExtractionCondition.SpeakerNotInTheMeeting => UiTexts.RefusedSpeakerNotInTheMeeting,
        ExtractionCondition.NoEvidence => UiTexts.RefusedNoEvidence,
        ExtractionCondition.NoSuchTurn => UiTexts.RefusedNoSuchTurn,
        ExtractionCondition.NotTheTurnCited => UiTexts.RefusedNotTheTurnCited,
        ExtractionCondition.QuoteNotInTheTurn => UiTexts.RefusedQuoteNotInTheTurn,
        ExtractionCondition.CitedAgainElsewhere => UiTexts.RefusedCitedAgainElsewhere,
        _ => throw new InvalidOperationException($"No screen has text for extraction condition '{condition}'."),
    };

    private void WhatItWasAbout(MeetingScreen screen)
    {
        ClassifyButton.IsEnabled = screen.ItMayBeFiled;

        if (_filing is not { Count: > 0 } filed)
        {
            TheFiling.Children.Add(new TextBlock
            {
                Text = In(UiTexts.ItIsFiledUnderNothing),
                Style = Chrome("FiledUnderNothing"),
            });

            return;
        }

        var places = filed
            .GroupBy(found => found.Path.Nodes[^1].Id)
            .Select(group => group.First().Path);

        foreach (var path in places)
        {
            var node = path.Nodes[^1].Id;

            var chip = new Button
            {
                Style = Chrome("FiledUnder"),
                Content = new TextBlock
                {
                    Text = DisplayFormatter.Inside([.. path.Nodes.Select(found => found.Name)]),
                    Style = Chrome("FiledUnderSays"),
                },
            };

            chip.Click += (_, _) => NodeChosen?.Invoke(this, node);
            TheFiling.Children.Add(chip);
        }
    }

    private void WhoSpokeSection()
    {
        var voices = _voices?.Voices ?? [];

        WhoSpokeCard.Visibility = voices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var voice in voices)
        {
            TheVoices.Children.Add(new TextBlock
            {
                Text = DisplayFormatter.Beside(
                    VoiceFormatter.ReadsAs(voice, _language), VoiceFormatter.TurnsSaid(voice.TurnsSaid, _language)),
                Style = Chrome("Data"),
            });
        }
    }

    private const string Times = "×";

    private void WordsSection(MeetingScreen screen)
    {
        WordsCard.Visibility = screen.ThereIsATranscription ? Visibility.Visible : Visibility.Collapsed;

        TheCorrectionsHere.Children.Clear();
        foreach (var seen in CorrectionMarks.Seen(_turns ?? []))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(new TextBlock { Text = seen.Before, Style = Chrome("Said") });
            row.Children.Add(new FontIcon
            {
                Glyph = "\uE72A",
                FontSize = (double)Application.Current.Resources["BodySize"],
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(new TextBlock { Text = seen.After, Style = Chrome("Said") });

            if (seen.Times > 1)
            {
                row.Children.Add(new TextBlock { Text = Times + seen.Times, Style = Chrome("Data") });
            }

            TheCorrectionsHere.Children.Add(row);
        }
    }

    private void TheMeetingItselfSection()
    {
        if (_read is not { } read || _removable is not { } may)
        {
            TheMeetingItself.Visibility = Visibility.Collapsed;
            return;
        }

        TheMeetingItself.Visibility = Visibility.Visible;
        ArchiveButton.Content = In(read.Meeting.ArchivedAt is null ? UiTexts.Archive : UiTexts.Unarchive);

        Offer(DeleteAudioButton, may.Audio is null, UiTexts.DeleteTheAudio);
        Offer(DeleteTranscriptButton, may.Transcript is null, UiTexts.DeleteTheTranscript);
        Offer(DeleteMeetingButton, may.Whole is null, UiTexts.DeleteTheMeeting);
    }

    private void Offer(Button press, bool offered, UiText says)
    {
        press.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        press.Content = In(says);
    }

    private static UiText? WhyItWillNotPlay(RecordedAudio recording) => recording switch
    {
        RecordedAudio.NoneYet => UiTexts.ThereIsNoRecordingUnderThisMeetingYet,
        RecordedAudio.NotWhereTheCorpusSaysItIs => UiTexts.TheRecordingFileIsMissing,
        RecordedAudio.Removed => UiTexts.TheAudioWasDeleted,
        RecordedAudio.Playable => null,
        _ => throw new InvalidOperationException($"This screen has no text for a recording that is '{recording}'."),
    };

    private void WhatWasLeft(WhatTheAiLeft left)
    {
        if (left.Abstract is not null || left.Body is not null)
        {
            var about = new StackPanel { Spacing = 10 };

            foreach (var words in new[] { left.Abstract, left.Body }.OfType<string>())
            {
                about.Children.Add(new TextBlock { Text = words, Style = Chrome("Said") });
            }

            TheSections.Children.Add(new Border { Style = Chrome("TheAbstract"), Child = about });
        }

        foreach (var kind in Enum.GetValues<LeftKind>())
        {
            if (left.Of(kind) is { Count: > 0 } things)
            {
                TheSections.Children.Add(SectionCard(kind, things));
            }
        }
    }

    private UIElement SectionCard(LeftKind kind, IReadOnlyList<LeftThing> things)
    {
        var inside = new StackPanel { Spacing = 12 };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

        heading.Children.Add(new TextBlock
        {
            Text = In(Section(kind)),
            Style = Chrome("SectionTitle"),
        });

        heading.Children.Add(new TextBlock
        {
            Text = things.Count.ToString(UiLanguages.Culture(_language)),
            Style = Chrome("SectionCount"),
            VerticalAlignment = VerticalAlignment.Bottom,
        });

        inside.Children.Add(heading);

        foreach (var thing in things)
        {
            inside.Children.Add(OneThing(thing));
        }

        return new Border { Style = Chrome("ReadingCard"), Child = inside };
    }

    private UIElement OneThing(LeftThing thing)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var said = new TextBlock { Text = thing.Says, Style = Chrome("Said") };
        Grid.SetColumn(said, 0);
        row.Children.Add(said);

        var pill = new Button
        {
            Content = DisplayFormatter.Long(thing.At),
            Style = Chrome("WhenItWasSaid"),
            VerticalAlignment = VerticalAlignment.Top,
        };

        AutomationProperties.SetHelpText(pill, In(UiTexts.WhereThisWasSaid));
        Grid.SetColumn(pill, 1);
        row.Children.Add(pill);

        var unfolded = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed,
        };

        pill.Click += (_, _) => OpenWhereItWasSaid(thing, unfolded);

        var whole = new StackPanel { Spacing = 0 };
        whole.Children.Add(row);
        whole.Children.Add(unfolded);
        return whole;
    }

    private void OpenWhereItWasSaid(LeftThing thing, StackPanel unfolded)
    {
        GoTo(thing.At);

        if (unfolded.Visibility is Visibility.Visible)
        {
            unfolded.Visibility = Visibility.Collapsed;
            return;
        }

        unfolded.Visibility = Visibility.Visible;

        if (unfolded.Children.Count > 0)
        {
            return;
        }

        foreach (var line in TheTranscriptAround(thing))
        {
            unfolded.Children.Add(line);
        }
    }

    private IReadOnlyList<UIElement> TheTranscriptAround(LeftThing thing)
    {
        if (_turns is not { } turns || _voices is not { } voices)
        {
            return [];
        }

        var first = Math.Max(0, thing.TurnOrdinal - MeetingReading.TurnsEitherSide);
        var last = thing.TurnOrdinal + MeetingReading.TurnsEitherSide;

        return
        [
            .. turns
                .Select(marked => marked.Turn)
                .Where(turn => turn.Ordinal >= first && turn.Ordinal <= last)
                .Select(turn => Spoken(
                    VoiceFormatter.ReadsAs(voices.ForLabel(turn.SpeakerLabel)!, _language), turn.Start, turn.Text)),
        ];
    }

    private UIElement Spoken(string who, Duration at, string text)
    {
        var line = new StackPanel { Spacing = 2 };

        line.Children.Add(new TextBlock
        {
            Text = DisplayFormatter.Beside(who, DisplayFormatter.Long(at)),
            Style = Chrome("Data"),
        });

        line.Children.Add(new TextBlock { Text = text, Style = Chrome("Quoted") });
        return line;
    }

    private void TheTranscriptSection()
    {
        if (_turns is not { Count: > 0 } turns || _voices is not { } voices)
        {
            TheTranscriptLines.ItemsSource = null;
            TheTranscriptCard.Visibility = Visibility.Collapsed;
            return;
        }

        TheTranscriptLines.ItemsSource = new List<TranscriptLine>(
            turns.Select(marked => new TranscriptLine(
                VoiceFormatter.ReadsAs(voices.ForLabel(marked.Turn.SpeakerLabel)!, _language),
                marked.Turn.Start,
                marked.Turn.Text,
                marked.Marks)));

        TheTranscriptCard.Visibility = Visibility.Visible;
    }

    private UIElement ATurn(TranscriptLine line)
    {
        var who = new TextBlock
        {
            Text = line.Who,
            Style = Chrome("Data"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var minute = new Button
        {
            Content = DisplayFormatter.Long(line.At),
            Style = Chrome("WhenItWasSaid"),
        };

        AutomationProperties.SetHelpText(minute, In(UiTexts.WhereThisWasSaid));
        minute.Click += (_, _) => GoTo(line.At);

        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        heading.Children.Add(who);
        heading.Children.Add(minute);

        var said = new TextBlock { Style = Chrome("Spoken") };
        TheWordsOf(said, line);
        CorrectionPill.OfferOver(said, Chrome("TheSelectionsPress"), In(UiTexts.CorrectThisWord), AskToCorrect);

        var turn = new StackPanel { Spacing = 2 };
        turn.Children.Add(heading);
        turn.Children.Add(said);
        return turn;
    }

    private void TheWordsOf(TextBlock said, TranscriptLine line)
    {
        var at = 0;
        foreach (var mark in line.Marks.OrderBy(mark => mark.Start))
        {
            if (mark.Length == 0 || mark.Start < at)
            {
                continue;
            }

            if (mark.Start > at)
            {
                said.Inlines.Add(new Run { Text = line.Text[at..mark.Start] });
            }

            var corrected = new Hyperlink { UnderlineStyle = UnderlineStyle.Single, Foreground = TheInk() };
            corrected.Inlines.Add(new Run { Text = line.Text.Substring(mark.Start, mark.Length) });
            corrected.Click += (_, _) => ShowTheCorrection(said, corrected, mark);
            said.Inlines.Add(corrected);
            at = mark.Start + mark.Length;
        }

        if (at < line.Text.Length || said.Inlines.Count == 0)
        {
            said.Inlines.Add(new Run { Text = line.Text[at..] });
        }

        if (line.Marks.Count > 0)
        {
            said.ActualThemeChanged += (_, _) =>
            {
                foreach (var corrected in said.Inlines.OfType<Hyperlink>())
                {
                    corrected.Foreground = TheInk();
                }
            };
        }
    }

    private Brush TheInk()
    {
        var theme = Root.ActualTheme == ElementTheme.Dark ? "Dark" : "Default";

        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(theme, out var themed)
                && themed is ResourceDictionary colours
                && colours.TryGetValue("InkBrush", out var ink))
            {
                return (Brush)ink;
            }
        }

        throw new InvalidOperationException("The application's resources hold no InkBrush for the theme it is drawn in.");
    }

    private void ShowTheCorrection(TextBlock said, Hyperlink corrected, CorrectionMark mark)
    {
        var inside = TheCorrection(mark);

        inside.RequestedTheme = said.ActualTheme;

        var flyout = new Flyout
        {
            Content = inside,
            FlyoutPresenterStyle = Chrome("TheCorrectionFlyout"),
            Placement = FlyoutPlacementMode.Bottom,
        };

        var at = corrected.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        flyout.ShowAt(said, new FlyoutShowOptions { Position = new Windows.Foundation.Point(at.X, at.Y + at.Height) });
    }

    private StackPanel TheCorrection(CorrectionMark mark)
    {
        var inside = new StackPanel { Spacing = 8 };

        foreach (var (label, words) in new[] { (UiTexts.TheWordBefore, mark.Before), (UiTexts.TheWordAfter, mark.After) })
        {
            var part = new StackPanel { Spacing = 2 };
            part.Children.Add(new TextBlock { Text = In(label), Style = Chrome("TheCorrectionLabel") });
            part.Children.Add(new TextBlock { Text = words, Style = Chrome("TheCorrectionWords") });
            inside.Children.Add(part);
        }

        return inside;
    }

    private void KeepAskingWhileWorkIsUnderWay(bool underWay)
    {
        if (underWay)
        {
            _workWatch.Start();
        }
        else
        {
            _workWatch.Stop();
        }
    }

    private void OnWorkWatch(object? sender, object e) => _ = AskTheWorkAsync();

    private async Task AskTheWorkAsync()
    {
        if (_askingTheWork || _meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        _askingTheWork = true;

        try
        {
            var owed = await Task.Run(() =>
            {
                using var context = CorpusDatabase.Open(folder);
                return new MeetingWork(context, TimeProvider.System).On(meeting);
            });

            if (_workWatch.IsEnabled && _meeting == meeting && _read is { } read && (owed.Stage, owed.Status) != (read.Screen.Owed.Stage, read.Screen.Owed.Status) && CommitTheName())
            {
                Draw(theRecordingToo: false);
            }
        }
        catch (MeetingStageException gone)
        {
            _workWatch.Stop();
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            ShowTheDataLine();
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            _workWatch.Stop();
            _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
            ShowTheDataLine();
        }
        finally
        {
            _askingTheWork = false;
        }
    }

    private void TheActOnOffer(MeetingScreen screen)
    {
        if (screen.WorkIsUnderWay)
        {
            Presses.Children.Add(WorkUnderWay(screen));
        }
        else
        {
            if (screen.TheActMayBeLeft)
            {
                var leave = new Button { Content = In(UiTexts.Ignore), Style = Chrome("TheNeutralOne") };
                leave.Click += (_, _) => Answer(decline: true);
                Presses.Children.Add(leave);
            }

            if (screen.TheActOffered is { } next)
            {
                var take = new Button
                {
                    Content = In(MeetingStatusFormatter.Action(next)),
                    Style = Chrome("TakeTheStage"),
                };

                take.Click += (_, _) => Answer(decline: false);
                Presses.Children.Add(take);
            }
        }

        if (screen.TheSummaryMayBeStopped)
        {
            var stop = new Button
            {
                Content = In(UiTexts.Stop),
                Style = Chrome("TakeTheStage"),
            };

            stop.Click += (_, _) => StopTheSummary();
            Presses.Children.Add(stop);
        }

        if (screen.TheSummaryMayBeAskedForAgain)
        {
            var again = new Button
            {
                Content = In(UiTexts.SummariseAgain),
                Style = Chrome("TakeTheStage"),
            };

            again.Click += (_, _) => SummariseAgain();
            Presses.Children.Add(again);
        }
    }

    private StackPanel WorkUnderWay(MeetingScreen screen)
    {
        var running = screen.Owed.Standing is StageStanding.Running;

        var says = new TextBlock
        {
            Text = In(MeetingStatusFormatter.Status(screen.Owed.Status)),
            Style = Chrome(running ? "TheWorkRuns" : "TheWorkWaits"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var ring = new ProgressRing { IsActive = true, Style = Chrome("TheWorkRing"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(ring, "work-ring");

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(ring);
        row.Children.Add(says);
        return row;
    }

    private void Answer(bool decline)
    {
        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            var work = new MeetingWork(context, TimeProvider.System);

            if (decline)
            {
                work.Decline(meeting);
            }
            else
            {
                work.Take(meeting);
            }
        }
        catch (MeetingStageException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        AfterWriting();
    }

    private void SummariseAgain()
    {
        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            new MeetingWork(context, TimeProvider.System).SummariseAgain(meeting);
        }
        catch (MeetingStageException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        AfterWriting();
    }

    private void StopTheSummary()
    {
        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            new MeetingWork(context, TimeProvider.System).StopTheSummary(meeting);
        }
        catch (MeetingStageException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        AfterWriting();
    }

    private void AfterWriting(bool theRecordingToo = false)
    {
        var said = _status.Line;
        Draw(theRecordingToo);
        _status.KeepsWhatWasSaid(said);

        if (_status.IsSaying)
        {
            ShowTheDataLine();
        }
    }

    private void OnNameLeft(object sender, RoutedEventArgs e)
    {
        if (_renaming && CommitTheName())
        {
            SwapToTheTitle();
        }
    }

    private bool TheNameIsWritten => _read is null
        || string.Equals(NameBox.Text ?? string.Empty, _nameAsRead, StringComparison.Ordinal);

    private void OnNameKey(object sender, KeyRoutedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;

            if (CommitTheName())
            {
                SwapToTheTitle();
            }
        }
        else if (e.Key is VirtualKey.Escape)
        {
            e.Handled = true;
            NameBox.Text = _nameAsRead;
            SwapToTheTitle();
        }
    }

    private bool CommitTheName()
    {
        if (_read is null || TheNameIsWritten)
        {
            return true;
        }

        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return true;
        }

        var typed = NameBox.Text ?? string.Empty;

        try
        {
            using var context = CorpusDatabase.Open(folder);
            new MeetingReading(context, TimeProvider.System).Name(meeting, typed);
            _nameAsRead = typed;
            return true;
        }
        catch (MeetingStageException gone)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            ShowTheDataLine();
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
            ShowTheDataLine();
        }

        return false;
    }

    private void OpenTheRecording(MeetingAsRead read)
    {
        if (!read.Screen.MayBePlayedBack || read.Audio is not { } recording)
        {
            SayThePlayerWillNot(In(WhyItWillNotPlay(read.Screen.TheRecording)
                ?? UiTexts.TheRecordingFileIsMissing));

            return;
        }

        try
        {
            _playing = Playback.Of(recording);
        }
        catch (Exception wont) when (ScreenFailures.Reportable(wont))
        {
            SayThePlayerWillNot(wont.Message);
            return;
        }

        ShowThePlayer(playable: true);

        _playing.Volume = (float)(VolumeSlider.Value / 100);
        ShowTheVolume();

        _movingTheTrack = true;
        Track.Maximum = Math.Max(1, _playing.Length.Milliseconds);
        Track.Value = 0;
        _movingTheTrack = false;

        LengthText.Text = DisplayFormatter.Long(_playing.Length);
        ShowWhereItIs();
        DrawTheMarks();
    }

    private void ShowThePlayer(bool playable)
    {
        Player.Visibility = playable ? Visibility.Visible : Visibility.Collapsed;
        PlayerStatusText.Visibility = Visibility.Collapsed;
        PlayerStatusText.Text = string.Empty;
    }

    private void SayThePlayerWillNot(string why)
    {
        Player.Visibility = Visibility.Collapsed;
        PlayerStatusText.Visibility = Visibility.Visible;
        PlayerStatusText.Text = UiTexts.ThisMeetingWillNotPlay.In(_language, why);
    }

    private void OnPlayOrPause(object sender, RoutedEventArgs e)
    {
        if (_playing is not { } playing)
        {
            return;
        }

        if (playing.IsPlaying)
        {
            playing.Pause();
            _watch.Stop();
        }
        else
        {
            playing.Play();
            _watch.Start();
        }

        ShowWhereItIs();
    }

    private void OnWatch(object? sender, object e)
    {
        if (_playing is not { } playing)
        {
            _watch.Stop();
            return;
        }

        if (playing.WhatStoppedIt is { } broke)
        {
            StopPlaying();
            SayThePlayerWillNot(broke.Message);
            return;
        }

        if (!playing.IsPlaying)
        {
            _watch.Stop();
        }

        ShowWhereItIs();
    }

    private void ShowWhereItIs()
    {
        if (_playing is not { } playing)
        {
            return;
        }

        var says = In(playing.IsPlaying ? UiTexts.Pause : UiTexts.Play);
        PlayGlyph.Glyph = playing.IsPlaying ? "\uE769" : "\uE768";
        AutomationProperties.SetName(PlayButton, says);
        ToolTipService.SetToolTip(PlayButton, says);
        AtText.Text = DisplayFormatter.Long(playing.At);

        _movingTheTrack = true;
        Track.Value = Math.Clamp(playing.At.Milliseconds, Track.Minimum, Track.Maximum);
        _movingTheTrack = false;
    }

    private void OnVolumeMoved(object sender, RangeBaseValueChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.NewValue > 0)
        {
            _volumeBeforeMute = e.NewValue;
        }

        if (_playing is { } playing)
        {
            playing.Volume = (float)(e.NewValue / 100);
        }

        ShowTheVolume();
    }

    private void OnMuteOrUnmute(object sender, RoutedEventArgs e) =>
        VolumeSlider.Value = VolumeSlider.Value > 0 ? 0 : _volumeBeforeMute;

    private void OnVolumeAreaEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerIsOverTheVolume = true;
        ShowTheVolume();
    }

    private void OnVolumeAreaExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerIsOverTheVolume = false;
        ShowTheVolume();
    }

    private void OnVolumeFocusChanged(object sender, RoutedEventArgs e) => ShowTheVolume();

    private void OnVolumePressed(object sender, PointerRoutedEventArgs e)
    {
        _volumeIsBeingDragged = true;
        ShowTheVolume();
    }

    private void OnVolumeLetGo(object sender, PointerRoutedEventArgs e)
    {
        _volumeIsBeingDragged = false;
        ShowTheVolume();
    }

    private void ShowTheVolume()
    {
        if (VolumeSlider is null || VolumeGlyph is null || VolumeButton is null)
        {
            return;
        }

        var level = VolumeSlider.Value;

        VolumeGlyph.Glyph = level switch
        {
            <= 0 => "",
            <= 66 => "",
            <= 133 => "",
            _ => "",
        };

        var says = In(level > 0 ? UiTexts.Mute : UiTexts.Unmute);
        AutomationProperties.SetName(VolumeButton, says);
        ToolTipService.SetToolTip(VolumeButton, says);

        var open = _pointerIsOverTheVolume
            || _volumeIsBeingDragged
            || HasTheKeyboard(VolumeSlider)
            || HasTheKeyboard(VolumeButton);

        if (open != AnimationHelper.IsShowing(VolumeSlider))
        {
            AnimationHelper.Widen(VolumeSlider, open);
        }
    }

    private static bool HasTheKeyboard(Control control) =>
        control.FocusState is FocusState.Keyboard or FocusState.Programmatic;

    private void OnTrackMoved(object sender, RangeBaseValueChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (_movingTheTrack || _playing is null)
        {
            return;
        }

        GoTo(Duration.FromMilliseconds((long)e.NewValue));
    }

    private void GoTo(Duration at)
    {
        if (_playing is not { } playing)
        {
            return;
        }

        playing.Seek(at);
        ShowWhereItIs();
    }

    private void DrawTheMarks()
    {
        Marks.Children.Clear();

        if (_read is not { } read || _playing is not { } playing)
        {
            return;
        }

        var length = playing.Length.Milliseconds;

        if (length <= 0 || Marks.ActualWidth <= 0)
        {
            return;
        }

        var run = Math.Max(0, Marks.ActualWidth - HowWideAMarkIs);

        foreach (var at in read.Screen.MarkedAlongTheMeeting)
        {
            var mark = new Rectangle { Style = Chrome("ACitationOnTheTrack"), Width = HowWideAMarkIs };
            Canvas.SetLeft(mark, Math.Clamp(at.Milliseconds / (double)length, 0, 1) * run);
            Marks.Children.Add(mark);
        }
    }

    private void OnTrackResized(object sender, SizeChangedEventArgs e) => DrawTheMarks();

    private void StopPlaying()
    {
        _watch.Stop();
        _playing?.Dispose();
        _playing = null;
        Marks.Children.Clear();
    }

    private void OnDeleteAudio(object sender, RoutedEventArgs e) => OnDelete(MeetingPart.Audio);

    private void OnDeleteTranscript(object sender, RoutedEventArgs e) => OnDelete(MeetingPart.Transcript);

    private void OnDeleteMeeting(object sender, RoutedEventArgs e) => OnDelete(MeetingPart.Whole);

    private async void OnDelete(MeetingPart part)
    {
        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        if (part is MeetingPart.Audio or MeetingPart.Whole)
        {
            StopPlaying();
        }

        var (title, loses) = part switch
        {
            MeetingPart.Audio => (UiTexts.DeleteTheAudio, UiTexts.DeletingTheAudioLoses),
            MeetingPart.Transcript => (UiTexts.DeleteTheTranscript, UiTexts.DeletingTheTranscriptLoses),
            MeetingPart.Whole => (UiTexts.DeleteTheMeeting, UiTexts.DeletingTheMeetingLoses),
            _ => throw new InvalidOperationException($"This screen has no deletion for '{part}'."),
        };

        var gone = false;

        try
        {
            if (!await AskFirstAsync(title, loses))
            {
                AfterWriting(theRecordingToo: part is not MeetingPart.Transcript);
                return;
            }

            var refused = await Task.Run(() =>
            {
                using var context = CorpusDatabase.Open(folder);
                var removal = new MeetingRemoval(context, UtcTimestamp.From(DateTimeOffset.UtcNow));

                if (removal.WhyNot(meeting, part) is { } why)
                {
                    return why;
                }

                removal.Remove(meeting, part);
                return (RemovalRefusal?)null;
            });

            gone = refused is null && part is MeetingPart.Whole;

            if (refused is { } because)
            {
                _status.Says(WhyItWasRefused(because));
            }
        }
        catch (MeetingStageException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception disk) when (disk is IOException or UnauthorizedAccessException)
        {
            _status.Says(UiTexts.ItCouldNotBeDeleted);
        }
        catch (Exception failed) when (ScreenFailures.Reportable(failed))
        {
            _status.Says(UiTexts.ItCouldNotBeDeleted);
        }

        if (_meeting != meeting)
        {
            return;
        }

        if (gone)
        {
            Close();
            Left?.Invoke(this, EventArgs.Empty);
            return;
        }

        AfterWriting(theRecordingToo: part is not MeetingPart.Transcript);
    }

    private async Task<bool> AskFirstAsync(UiText title, UiText whatGoes)
    {
        var dialogue = new ContentDialog
        {
            Style = (Style)Application.Current.Resources["Notice"],
            Title = In(title),
            Content = new TextBlock
            {
                Text = In(whatGoes),
                Style = (Style)Application.Current.Resources["BodyText"],
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = In(UiTexts.Delete),
            CloseButtonText = In(UiTexts.Cancel),
            XamlRoot = XamlRoot,
        };

        if (XamlRoot?.Content is FrameworkElement root)
        {
            dialogue.RequestedTheme = root.ActualTheme;
        }

        return await dialogue.ShowAsync() == ContentDialogResult.Primary;
    }

    private static UiText WhyItWasRefused(RemovalRefusal why) => why switch
    {
        RemovalRefusal.WorkIsUnderWay => UiTexts.NotWhileWorkIsUnderWay,
        RemovalRefusal.ARecordingOfItIsWaiting => UiTexts.NotWhileItsRecordingWaits,
        RemovalRefusal.NothingToRemove or RemovalRefusal.TheOtherHalfIsGone => UiTexts.ThatIsNoLongerHowItWas,
        _ => throw new InvalidOperationException($"This screen has no sentence for a refusal that is '{why}'."),
    };

    private void OnArchive(object sender, RoutedEventArgs e)
    {
        if (_meeting is not { } meeting || Corpus().Folder is not { } folder || _read is not { } read)
        {
            return;
        }

        var archiving = read.Meeting.ArchivedAt is null;
        var done = false;

        try
        {
            using var context = CorpusDatabase.Open(folder);
            var removal = new MeetingRemoval(context, UtcTimestamp.From(DateTimeOffset.UtcNow));

            if (archiving)
            {
                removal.Archive(meeting);
            }
            else
            {
                removal.PutBack(meeting);
            }

            done = true;
        }
        catch (MeetingStageException stale)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        if (done && archiving)
        {
            Close();
            Left?.Invoke(this, EventArgs.Empty);
            return;
        }

        AfterWriting();
    }

    public void GoBack()
    {
        if (!CommitTheName())
        {
            return;
        }

        Close();
        Left?.Invoke(this, EventArgs.Empty);
    }

    private void OnClassify(object sender, RoutedEventArgs e)
    {
        if (!CommitTheName())
        {
            return;
        }

        Pause();

        if (_meeting is { } meeting)
        {
            Classify?.Invoke(this, meeting);
        }
    }

    private void OnNameTheVoices(object sender, RoutedEventArgs e)
    {
        if (!CommitTheName())
        {
            return;
        }

        Pause();

        if (_meeting is { } meeting)
        {
            NameTheVoices?.Invoke(this, meeting);
        }
    }

    private void OnCorrectWords(object sender, RoutedEventArgs e) => AskToCorrect(null);

    private void AskToCorrect(string? asWritten)
    {
        if (!CommitTheName())
        {
            return;
        }

        Pause();

        if (_meeting is { } meeting)
        {
            CorrectWords?.Invoke(this, new CorrectionRequest(meeting, asWritten));
        }
    }
}
