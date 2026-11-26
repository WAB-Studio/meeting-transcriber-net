using System.Globalization;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.Foundation;

using Duration = MeetingTranscriber.Domain.Time.Duration;

namespace MeetingTranscriber.App.Views;

public sealed partial class MeetingListView : UserControl
{
    private readonly List<MeetingAndWork> _meetings = [];

    private readonly Dictionary<string, WhatSurvived> _survived =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _wouldNotRead = new(StringComparer.OrdinalIgnoreCase);

    private CorpusFolder? _corpus;

    private UiLanguage _language;
    private readonly ScreenStatus _status = new();

    private Guid? _beingSaved;

    private IReadOnlyList<WaitingRow> _waiting = [];

    private readonly Dictionary<string, Button> _presses = new(StringComparer.OrdinalIgnoreCase);

    private string? _keeping;

    private bool _closed;

    private MeetingsWatch? _watch;

    private bool _theListRead = true;

    private bool _thereWasACorpus;

    public MeetingListView()
    {
        InitializeComponent();
    }

    public event EventHandler? OpennessChanged;

    public event EventHandler<Guid>? MeetingChosen;

    public bool HasTheWholeWindow { get; private set; }

    public void Open(CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The meetings drawer already has a corpus.");
        }

        _corpus = corpus;

        _thereWasACorpus = corpus.HoldsACorpus;

        if (corpus.Folder is { } folder)
        {
            _watch = new MeetingsWatch(folder, TimeProvider.System);
            _watch.Changed += OnTheCorpusChanged;
            _watch.Start();
        }
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();
        ShowWhichPositionItIsIn();
        ShowWhetherItIsSearching();

        Read();
    }

    public void BeingSavedNow(Guid? meeting) => _beingSaved = meeting;

    public void Closing()
    {
        _closed = true;

        _watch?.Dispose();
        _watch = null;
    }

    private void OnTheCorpusChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed)
            {
                return;
            }

            var said = _theListRead ? _status.Line : null;
            Read();
            _status.KeepsWhatWasSaid(said);
            SaysWhatItIsShowing();
        });

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private static (UiText Says, string Surface) Reads(WaitingStanding waiting) => waiting switch
    {
        WaitingStanding.StillBeingRecorded => (UiTexts.ItIsBeingRecordedRightNow, "MeetingCard"),
        WaitingStanding.BeingSavedNow => (UiTexts.SavingTheMeeting, "MeetingCard"),
        WaitingStanding.Waiting => (UiTexts.TheApplicationClosedInTheMiddleOfThisOne, "WaitingOnADecision"),
        WaitingStanding.CannotBecomeAMeeting => (UiTexts.ThisCannotBecomeAMeeting, "SomethingIsLost"),
        WaitingStanding.CouldNotBeReadThrough => (UiTexts.TheBlocksOfThisOneWouldNotRead, "SomethingIsLost"),
        _ => throw new InvalidOperationException(
            $"This screen has no text for a waiting recording that is '{waiting}'."),
    };

    private static UiText Words(WhyNotAMeeting why) => why switch
    {
        WhyNotAMeeting.NothingSaysWhichMeetingItIs => UiTexts.NothingHereSaysWhichMeetingItIs,
        WhyNotAMeeting.WhatItSaysAboutItselfCannotBeRead => UiTexts.WhatItSaysAboutItselfCannotBeRead,
        WhyNotAMeeting.ItIsInAnotherMeetingsFolder => UiTexts.ItIsInAnotherMeetingsFolder,
        WhyNotAMeeting.ThisCorpusHasNoSuchMeeting => UiTexts.ThisCorpusHasNoSuchMeeting,
        WhyNotAMeeting.NotAllOfItsSourcesAreHere => UiTexts.NotAllOfItsSourcesAreHere,
        _ => throw new InvalidOperationException(
            $"This screen has no words for a recording that is not a meeting because '{why}'."),
    };

    private string? Because(WaitingRecording recording) =>
        recording.Unrecoverable is { } reason ? Words(reason.Why).In(_language, [.. reason.Says]) : null;

    public void Read()
    {
        _meetings.Clear();
        _waiting = [];
        _status.Nothing();

        var answered = true;

        IReadOnlyList<WaitingRecording> recordings = [];

        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
        }
        else if (CorpusDatabase.HoldsACorpus(folder))
        {
            _thereWasACorpus = true;

            try
            {
                using var context = CorpusDatabase.Open(folder);
                _meetings.AddRange(new MeetingWork(context, TimeProvider.System).Listed());

                recordings = WaitingRecordings.In(context);
                _waiting = WaitingRows.Of(recordings, _beingSaved, _wouldNotRead);
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
                answered = false;
            }
        }
        else if (_thereWasACorpus)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, folder.FullName);
        }

        Render();
        ReadWhatSurvived();

        _theListRead = answered;

        if (IsSearching && SearchBox.Text.Length > 0)
        {
            RunTheSearch(SearchBox.Text);
        }

        if (answered)
        {
            _watch?.TheListHasRead(_meetings, recordings);
        }
        else
        {
            _watch?.TheListCouldNotRead();
        }
    }

    private void ReadWhatSurvived()
    {
        var unread = new List<WaitingRow>();
        foreach (var row in _waiting)
        {
            if (row.MayBeReadThrough && _asked.Add(row.Recording.Folder.FullName))
            {
                unread.Add(row);
            }
        }

        if (unread.Count == 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            foreach (var row in unread)
            {
                WhatSurvived? survived = null;

                try
                {
                    survived = row.Recording.Read();
                }
                catch (Exception unreadable)
                {
                    _ = unreadable;
                }

                var folder = row.Recording.Folder.FullName;

                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_closed)
                    {
                        return;
                    }

                    if (survived is null)
                    {
                        _wouldNotRead.Add(folder);
                        _waiting = WaitingRows.Of(
                            _waiting.Select(other => other.Recording), _beingSaved, _wouldNotRead);
                    }
                    else
                    {
                        _survived[folder] = survived;
                    }

                    Render();
                });
            }
        });
    }

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException("The meetings drawer was read before it was opened.");

    private void OnToggleOpenness(object sender, RoutedEventArgs e) => TakeTheWholeWindow(!HasTheWholeWindow);

    private void TakeTheWholeWindow(bool whole)
    {
        if (HasTheWholeWindow == whole)
        {
            return;
        }

        HasTheWholeWindow = whole;
        ShowWhichPositionItIsIn();

        OpennessChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowWhichPositionItIsIn()
    {
        var next = In(HasTheWholeWindow
            ? UiTexts.BringTheMeetingsBackDown
            : UiTexts.OpenTheMeetingsWhole);

        OpennessButton.Content = new FontIcon { Glyph = HasTheWholeWindow ? "" : "", FontSize = (double)Application.Current.Resources["BodySize"] };
        AutomationProperties.SetName(OpennessButton, next);
        ToolTipService.SetToolTip(OpennessButton, next);
    }

    private void ShowWhetherItIsSearching()
    {
        var offered = In(IsSearching ? UiTexts.CloseTheSearch : UiTexts.SearchTheMeetings);

        SearchButton.Content = new FontIcon
        {
            Glyph = IsSearching ? "\uE711" : "\uE721",
            FontSize = (double)Application.Current.Resources["BodySize"],
        };
        AutomationProperties.SetName(SearchButton, offered);
        ToolTipService.SetToolTip(SearchButton, offered);
        SearchBox.PlaceholderText = In(UiTexts.SearchTheMeetings);
        AutomationProperties.SetName(SearchBox, In(UiTexts.SearchTheMeetings));
    }

    private bool IsSearching => SearchBox.Visibility is Visibility.Visible;

    private bool _wholeBeforeTheSearch;

    private bool _searchIsRunning;

    private string? _searchWaiting;

    private IReadOnlyList<MeetingFound>? _found;

    private void OnSearchPressed(object sender, RoutedEventArgs e)
    {
        if (IsSearching)
        {
            CloseTheSearch();
            return;
        }

        _wholeBeforeTheSearch = HasTheWholeWindow;
        TakeTheWholeWindow(true);

        SearchBox.Text = string.Empty;
        SearchBox.Visibility = Visibility.Visible;
        MeetingsTitle.Visibility = Visibility.Collapsed;
        ShowWhetherItIsSearching();
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            CloseTheSearch();
        }
    }

    private void OnSearchTyped(object sender, TextChangedEventArgs e)
    {
        if (!IsSearching)
        {
            return;
        }

        if (SearchBox.Text.Length == 0)
        {
            CloseTheSearch();
            return;
        }

        RunTheSearch(SearchBox.Text);
    }

    private void CloseTheSearch()
    {
        if (!IsSearching)
        {
            return;
        }

        SearchBox.Visibility = Visibility.Collapsed;
        SearchBox.Text = string.Empty;
        MeetingsTitle.Visibility = Visibility.Visible;
        _found = null;
        _searchWaiting = null;

        ShowWhetherItIsSearching();
        TakeTheWholeWindow(_wholeBeforeTheSearch);
        Render();
    }

    private async void RunTheSearch(string typed)
    {
        if (_searchIsRunning)
        {
            _searchWaiting = typed;
            return;
        }

        _searchIsRunning = true;
        _searchWaiting = null;

        IReadOnlyList<MeetingFound>? found = null;
        string? failed = null;

        try
        {
            var folder = Corpus().Folder;
            found = await Task.Run(() => AskTheCorpus(folder, typed));
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            failed = unreadable.Message;
        }

        _searchIsRunning = false;

        if (_closed || !IsSearching)
        {
            return;
        }

        if (!string.Equals(typed, SearchBox.Text, StringComparison.Ordinal))
        {
            if (SearchBox.Text.Length > 0)
            {
                RunTheSearch(SearchBox.Text);
            }

            return;
        }

        if (found is not null)
        {
            _found = found;
            Render();
        }

        if (failed is not null)
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, failed);
            SaysWhatItIsShowing();
        }

        if (_searchWaiting is { } next)
        {
            RunTheSearch(next);
        }
    }

    private static IReadOnlyList<MeetingFound> AskTheCorpus(DirectoryInfo? folder, string typed)
    {
        if (folder is null || !CorpusDatabase.HoldsACorpus(folder))
        {
            return [];
        }

        using var context = CorpusDatabase.Open(folder);
        return MeetingSearch.Find(context, typed);
    }

    private UIElement Found(MeetingFound found)
    {
        var line = new StackPanel { Spacing = 4 };
        line.Children.Add(OpenPress(found.Meeting));

        var data = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        data.Children.Add(new TextBlock { Text = DisplayFormatter.When(found.Meeting), Style = Chrome("MeetingWhen") });
        data.Children.Add(new TextBlock
        {
            Text = In(found.Band switch
            {
                SearchBand.Filing => UiTexts.FoundInTheFiling,
                SearchBand.Summary => UiTexts.FoundInTheSummary,
                SearchBand.Transcript => UiTexts.TheTranscript,
                SearchBand.Similar => UiTexts.FoundAlike,
                _ => throw new ArgumentOutOfRangeException(nameof(found), found.Band, "No word names this band."),
            }),
            Style = Chrome("MeetingLine"),
        });
        line.Children.Add(data);

        return new Border { Style = Chrome("MeetingCard"), Child = line };
    }

    private void Render()
    {
        SaysWhatItIsShowing();

        var place = WhereTheyWere();

        _presses.Clear();
        Cards.Children.Clear();

        if (IsSearching && _found is { } found)
        {
            foreach (var one in found)
            {
                Cards.Children.Add(Found(one));
            }

            if (found.Count == 0)
            {
                Cards.Children.Add(new TextBlock
                {
                    Text = In(UiTexts.NothingFound),
                    Style = Chrome("MeetingWhen"),
                });
            }
        }
        else
        {
            foreach (var row in _waiting)
            {
                Cards.Children.Add(WaitingCard(row));
            }

            var drawn = _waiting.Select(row => row.Recording.MeetingId).OfType<Guid>().ToHashSet();

            foreach (var entry in _meetings)
            {
                if (!drawn.Contains(entry.Meeting.Id))
                {
                    Cards.Children.Add(Card(entry));
                }
            }

            if (_meetings.Count == 0 && _waiting.Count == 0 && !_status.IsSaying)
            {
                Cards.Children.Add(new TextBlock
                {
                    Text = In(UiTexts.NoMeetingsHereYet),
                    Style = Chrome("MeetingWhen"),
                });
            }
        }

        PutThemBack(place);
    }

    private void SaysWhatItIsShowing()
    {
        MeetingsStatusText.Text = _status.In(_language);
    }

    private readonly record struct TheirPlace(string? Press, FocusState How);

    private TheirPlace WhereTheyWere()
    {
        if (XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not Control focused)
        {
            return default;
        }

        var id = AutomationProperties.GetAutomationId(focused);

        return _presses.ContainsKey(id)
            && focused.FocusState is not FocusState.Unfocused
            && WhereItCanBeSeen(focused)
                ? new TheirPlace(id, focused.FocusState)
                : default;
    }

    private bool WhereItCanBeSeen(FrameworkElement press)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return false;
        }

        var sits = press
            .TransformToVisual(this)
            .TransformBounds(new Rect(0, 0, press.ActualWidth, press.ActualHeight));

        sits.Intersect(new Rect(0, 0, ActualWidth, ActualHeight));

        return !sits.IsEmpty;
    }

    private void PutThemBack(TheirPlace place)
    {
        if (place.Press is not { } id || !_presses.TryGetValue(id, out var press))
        {
            return;
        }

        if (press.Focus(place.How))
        {
            return;
        }

        void WhenItIsThere(object sender, RoutedEventArgs e)
        {
            press.Loaded -= WhenItIsThere;
            PutThemBack(place);
        }

        press.Loaded += WhenItIsThere;
    }

    private UIElement WaitingCard(WaitingRow row)
    {
        var lines = new StackPanel { Spacing = 4 };
        var (says, surface) = Reads(row.Standing);

        var named = row.Recording.Meeting?.Title is { } title && !string.IsNullOrWhiteSpace(title);

        lines.Children.Add(new TextBlock
        {
            Text = named ? row.Recording.Meeting!.Title! : In(UiTexts.AMeetingNobodyHasNamed),
            Style = Chrome(named ? "MeetingName" : "MeetingUnnamed"),
        });

        lines.Children.Add(new TextBlock
        {
            Text = WhatIsThere(row),
            Style = Chrome("MeetingWhen"),
        });

        lines.Children.Add(new TextBlock
        {
            Text = TextLine.Says(says, Because(row.Recording)).In(_language),
            Style = Chrome("MeetingLine"),
        });

        if (Answers(row) is { } answers)
        {
            lines.Children.Add(answers);
        }

        return new Border { Style = Chrome(surface), Child = Marked(surface, lines) };
    }

    private UIElement Marked(string surface, UIElement lines)
    {
        if (!string.Equals(surface, "SomethingIsLost", StringComparison.Ordinal))
        {
            return lines;
        }

        var withTheMark = new Grid { ColumnSpacing = 12 };
        withTheMark.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        withTheMark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var mark = (FrameworkElement)((DataTemplate)Root.Resources["SomethingIsLostMark"]).LoadContent();
        Grid.SetColumn(mark, 0);
        Grid.SetColumn((FrameworkElement)lines, 1);

        withTheMark.Children.Add(mark);
        withTheMark.Children.Add(lines);

        return withTheMark;
    }

    private string WhatIsThere(WaitingRow row)
    {
        var line = new List<string>();

        if ((row.Recording.Meeting?.StartedAt ?? row.Recording.Spooled.Card?.StartedAt) is { } began)
        {
            line.Add(DisplayFormatter.At(began));
        }

        if (_survived.GetValueOrDefault(row.Recording.Folder.FullName) is { } survived)
        {
            line.Add(DisplayFormatter.Long(survived.Length));
        }

        line.Add(string.Create(
            CultureInfo.InvariantCulture, $"{row.Recording.Bytes / 1024d / 1024d:0.0} MB"));

        return DisplayFormatter.Beside([.. line]);
    }

    private UIElement? Answers(WaitingRow row)
    {
        var offered = ReadThrough(row) && !BeingKept(row);
        var thrown = offered && row.Allows(WaitingAnswer.Discard);
        var kept = offered && _keeping is null && row.Allows(WaitingAnswer.Keep);

        if (!thrown && !kept)
        {
            return null;
        }

        var answers = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
        };

        if (thrown)
        {
            var discard = new Button
            {
                Content = In(UiTexts.Discard),
                Style = Chrome("ItLosesSomething"),
            };

            KnownAs(discard, RowPresses.ToAnswer(row.Recording.Folder.Name, WaitingAnswer.Discard));
            discard.Click += (_, _) => Decide(row, WaitingAnswer.Discard);
            answers.Children.Add(discard);
        }

        if (kept)
        {
            var keep = new Button { Content = In(UiTexts.Keep), Style = Chrome("TakeTheStage") };
            KnownAs(keep, RowPresses.ToAnswer(row.Recording.Folder.Name, WaitingAnswer.Keep));
            keep.Click += (_, _) => Decide(row, WaitingAnswer.Keep);
            answers.Children.Add(keep);
        }

        return answers;
    }

    private bool ReadThrough(WaitingRow row) => !row.MayBeReadThrough
        || _survived.ContainsKey(row.Recording.Folder.FullName)
        || _wouldNotRead.Contains(row.Recording.Folder.FullName);

    private bool BeingKept(WaitingRow row) => _keeping is { } folder
        && string.Equals(folder, row.Recording.Folder.FullName, StringComparison.OrdinalIgnoreCase);

    private UIElement Card(MeetingAndWork entry)
    {
        var line = new Grid { ColumnSpacing = 16, RowSpacing = 4 };

        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var data = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };

        Grid.SetRow(data, 1);
        line.Children.Add(data);

        var open = OpenPress(entry.Meeting);
        Grid.SetColumn(open, 0);
        line.Children.Add(open);

        var when = new TextBlock
        {
            Text = DisplayFormatter.When(entry.Meeting),
            Style = Chrome("MeetingWhen"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        data.Children.Add(when);

        var status = new TextBlock
        {
            Text = In(entry.Meeting.Id == _beingSaved
                ? UiTexts.SavingTheMeeting
                : MeetingStatusFormatter.Status(entry.Owed.Status)),
            Style = entry.Meeting.Id == _beingSaved
                ? Chrome("MeetingLine")
                : entry.Owed.Status switch
                {
                    MeetingStatus.Transcribing or MeetingStatus.Summarising => Chrome("MeetingRunning"),
                    MeetingStatus.Stopped => Chrome("MeetingStoppedOnAPerson"),
                    _ => Chrome("MeetingLine"),
                },
            VerticalAlignment = VerticalAlignment.Center,
        };

        data.Children.Add(status);

        if (entry.MayBeTriedAgain
            || (entry.Owed.Next is not null && (entry.Owed.MayBeTaken || entry.Owed.MayBeLeft)))
        {
            var presses = Presses(entry);

            Grid.SetColumn(presses, 1);
            Grid.SetRowSpan(presses, 2);
            line.Children.Add(presses);
        }

        if (entry.Owed.Failed is { } failed)
        {
            var why = new TextBlock
            {
                Text = failed is JobFailure.MemoryFileInTheWay
                    && App.GetService<ClaudeCodeService>().MemoryFileInTheWay() is { } inTheWay
                    ? TextLine.Says(UiTexts.NotSentMoveThisMemoryFile, inTheWay.FullName).In(_language)
                    : In(MeetingStatusFormatter.Failed(failed)),
                Style = Chrome("MeetingFailed"),
            };

            Grid.SetRow(why, 2);
            Grid.SetColumnSpan(why, 2);
            line.Children.Add(why);
        }

        return new Border { Style = Chrome("MeetingCard"), Child = line };
    }

    private Button OpenPress(Meeting meeting)
    {
        var named = !string.IsNullOrWhiteSpace(meeting.Title);

        var open = new Button
        {
            Content = new TextBlock
            {
                Text = named ? meeting.Title : In(UiTexts.AMeetingNobodyHasNamed),
                Style = Chrome(named ? "MeetingName" : "MeetingUnnamed"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
            Style = Chrome("MeetingOpen"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        AutomationProperties.SetName(
            open,
            named ? meeting.Title : In(UiTexts.AMeetingNobodyHasNamed));

        KnownAs(open, RowPresses.ToOpen(meeting.Id));

        open.Click += (_, _) => MeetingChosen?.Invoke(this, meeting.Id);

        return open;
    }

    private Style Chrome(string named) => (Style)Root.Resources[named];

    private void KnownAs(Button press, string id)
    {
        AutomationProperties.SetAutomationId(press, id);
        _presses[id] = press;
    }

    private StackPanel Presses(MeetingAndWork entry)
    {
        var meeting = entry.Meeting.Id;
        var owed = entry.Owed;
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (owed.MayBeLeft)
        {
            var leave = new Button { Content = In(UiTexts.Ignore), Style = Chrome("TheNeutralOne") };
            KnownAs(leave, RowPresses.ToLeave(meeting));
            leave.Click += (_, _) => Answer(meeting, decline: true);
            row.Children.Add(leave);
        }

        if (entry.MayBeTriedAgain)
        {
            var tryAgain = new Button { Content = In(UiTexts.TryAgain), Style = Chrome("TakeTheStage") };
            KnownAs(tryAgain, RowPresses.ToTryAgain(meeting));
            tryAgain.Click += (_, _) => Retry(meeting);
            row.Children.Add(tryAgain);
        }
        else if (owed.MayBeTaken && owed.Next is { } next)
        {
            var take = new Button { Content = In(MeetingStatusFormatter.Action(next)), Style = Chrome("TakeTheStage") };

            KnownAs(take, RowPresses.ToTake(meeting, next));
            take.Click += (_, _) => Answer(meeting, decline: false);
            row.Children.Add(take);
        }

        return row;
    }

    private void Press(Action<MeetingWork> attempt, UiText succeeded)
    {
        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
            SaysWhatItIsShowing();
            return;
        }

        TextLine said;

        try
        {
            using var context = CorpusDatabase.Open(folder);
            attempt(new MeetingWork(context, TimeProvider.System));
            said = TextLine.Says(succeeded);
        }
        catch (MeetingStageException)
        {
            said = TextLine.Says(UiTexts.ThatIsNoLongerHowItWas);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            said = TextLine.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        Read();
        _status.KeepsWhatWasSaid(said);
        SaysWhatItIsShowing();
    }

    private void Answer(Guid meeting, bool decline) => Press(
        work =>
        {
            if (decline)
            {
                work.Decline(meeting);
            }
            else
            {
                work.Take(meeting);
            }
        },
        decline ? UiTexts.ItIsIgnoredForNow : UiTexts.ItIsInTheQueueNow);

    private void Retry(Guid meeting) => Press(work => work.TryAgain(meeting), UiTexts.ItIsInTheQueueNow);

    private async void Decide(WaitingRow row, WaitingAnswer answer)
    {
        if (BeingKept(row)
            || (answer == WaitingAnswer.Keep && _keeping is not null)
            || !row.Allows(answer)
            || !ReadThrough(row))
        {
            return;
        }

        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
            SaysWhatItIsShowing();
            return;
        }

        var waiting = row.Recording.Folder.FullName;
        TextLine said;

        if (answer == WaitingAnswer.Discard)
        {
            try
            {
                var again = FoundAgain(folder, waiting);

                again?.Spooled.Discard();
                said = TextLine.Says(
                    again is null ? UiTexts.ThatIsNoLongerHowItWas : UiTexts.TheRecordingIsGone);
            }
            catch (Exception refused) when (ScreenFailures.Reportable(refused))
            {
                said = TextLine.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
            }

            Read();

            _status.KeepsWhatWasSaid(
                _keeping is null ? said : TextLine.Says(UiTexts.TheRecordingIsBeingKept));
            SaysWhatItIsShowing();
            return;
        }

        _keeping = waiting;
        _status.Says(UiTexts.TheRecordingIsBeingKept);
        Render();

        try
        {
            var kept = await Task.Run(() =>
            {
                using var context = CorpusDatabase.Open(folder);

                var again = WaitingRecordings.In(context).FirstOrDefault(other =>
                    string.Equals(other.Folder.FullName, waiting, StringComparison.OrdinalIgnoreCase));

                if (again is null)
                {
                    return false;
                }

                WaitingRecordings.Recover(
                    context, again, UtcTimestamp.From(TimeProvider.System.GetUtcNow()));

                return true;
            });

            said = TextLine.Says(kept ? UiTexts.ItIsAMeetingNow : UiTexts.ThatIsNoLongerHowItWas);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            said = TextLine.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }
        finally
        {
            _keeping = null;
        }

        if (_closed)
        {
            return;
        }

        Read();
        _status.KeepsWhatWasSaid(said);
        SaysWhatItIsShowing();
    }

    private static WaitingRecording? FoundAgain(DirectoryInfo corpus, string waiting)
    {
        using var context = CorpusDatabase.Open(corpus);

        return WaitingRecordings.In(context).FirstOrDefault(other =>
            string.Equals(other.Folder.FullName, waiting, StringComparison.OrdinalIgnoreCase));
    }
}
