using System.Globalization;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Corrections;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.EntityFrameworkCore;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class CorrectionsView : UserControl
{
    private static readonly TimeSpan AfterTyping = TimeSpan.FromMilliseconds(400);

    private readonly DispatcherQueueTimer _typing;
    private readonly ScreenStatus _status = new();

    private readonly HashSet<string> _ticked = new(StringComparer.Ordinal);

    private CorpusFolder? _corpus;
    private UiLanguage _language;

    private Guid? _meeting;

    private Held? _held;

    private IReadOnlyList<WrittenForm> _forms = [];

    private string _searched = string.Empty;

    private List<SuspectWord> _suspects = [];

    private int _generation;

    private int _search;

    private string? _asked;

    private string? _pinned;

    private bool _theyAreToBeTicked;

    private bool _saving;

    private void Saving(bool value)
    {
        if (_saving == value)
        {
            return;
        }

        _saving = value;
        MayGoBackChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool _drawing;

    public CorrectionsView()
    {
        InitializeComponent();

        _typing = DispatcherQueue.CreateTimer();
        _typing.Interval = AfterTyping;
        _typing.IsRepeating = false;
        _typing.Tick += OnTypingPaused;
    }

    public event EventHandler? Left;

    public bool IsOpen => _meeting is not null;

    public void Open(CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The screen that corrects words already has a corpus.");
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

    public void Show(Guid meetingId, string? asWritten = null)
    {
        Reset();
        _meeting = meetingId;
        _asked = string.IsNullOrWhiteSpace(asWritten) ? null : asWritten.Trim();

        if (_asked is not null)
        {
            _drawing = true;
            TypedField.Text = _asked;
            _drawing = false;
        }

        _ = ReadAsync(meetingId, ++_generation);
        Render();
    }

    public void Close()
    {
        Reset();
        _meeting = null;
        WhichMeetingText.Text = string.Empty;
        Render();
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException(
            "The screen that corrects words was never given a corpus, so it has no meeting to show.");

    private Style Chrome(string named) => (Style)Root.Resources[named];

    private void Reset()
    {
        _generation++;
        _search++;
        _typing.Stop();
        _held = null;
        _forms = [];
        _searched = string.Empty;
        _suspects = [];
        _ticked.Clear();
        _asked = null;
        _pinned = null;
        _theyAreToBeTicked = false;
        _status.Nothing();
        Saving(false);

        ClearTheField();
    }

    private void ClearTheField()
    {
        _drawing = true;
        TypedField.Text = string.Empty;
        _drawing = false;
    }

    private sealed record Held(
        Meeting Meeting,
        IReadOnlyList<(Guid Node, IReadOnlyList<string> Path)> Places,
        IReadOnlyDictionary<Guid, string[]> Paths,
        UnpromptedWords Unprompted,
        IReadOnlyList<WordCorrected> Corrected,
        IReadOnlySet<string> AlreadyWrittenByACorrection);

    private async Task ReadAsync(Guid meetingId, int generation)
    {
        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
            Render();
            return;
        }

        try
        {
            var held = await Task.Run(() => Read(folder, meetingId));

            if (generation != _generation)
            {
                return;
            }

            _held = held;
            _suspects = [.. held.Unprompted.Suspects];
            WhichMeetingText.Text = DisplayFormatter.Which(held.Meeting);

            if (_asked is { } asked)
            {
                _asked = null;

                if (held.AlreadyWrittenByACorrection.Contains(asked))
                {
                    _status.Says(UiTexts.AlreadyCorrected);
                }
                else
                {
                    _pinned = asked;
                    _theyAreToBeTicked = true;
                    Render();
                    await SearchAsync();
                    _ = TypedField.Focus(FocusState.Programmatic);
                    TypedField.SelectAll();
                    return;
                }
            }
        }
        catch (MeetingStageException gone)
        {
            if (generation != _generation)
            {
                return;
            }

            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            if (generation != _generation)
            {
                return;
            }

            _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
        }

        Render();
    }

    private static Held Read(DirectoryInfo folder, Guid meetingId)
    {
        using var context = CorpusDatabase.Open(folder);

        var meeting = new MeetingReading(context, TimeProvider.System).Row(meetingId);

        var classifying = new MeetingClassifying(context, TimeProvider.System);

        var places = classifying.Places(meetingId);
        var paths = places.ToDictionary(place => place.Node, place => place.Path.ToArray());

        var made = context.TerminologyCorrections
            .AsNoTracking()
            .Where(correction => correction.MeetingId == null)
            .ToList();

        var existing = context.Nodes.AsNoTracking().Select(node => node.Id).ToHashSet();
        foreach (var node in made.Select(correction => correction.NodeId).OfType<Guid>().Distinct())
        {
            if (!paths.ContainsKey(node) && existing.Contains(node))
            {
                paths[node] = [.. classifying.PathTo(node).Nodes.Select(step => step.Name)];
            }
        }

        var written = MeetingRenderer.CorrectionsReaching(context, meetingId)
            .Select(correction => correction.CorrectText)
            .ToHashSet(StringComparer.Ordinal);

        return new Held(
            meeting, places, paths, FindingCorrections.UnpromptedIn(context, meetingId), WordsScreen.Corrected(made), written);
    }

    private void OnTyped(object sender, TextChangedEventArgs e)
    {
        if (_drawing)
        {
            return;
        }

        _typing.Stop();
        _typing.Start();
        RefreshSave();
    }

    private void OnTypingPaused(DispatcherQueueTimer sender, object args)
    {
        _typing.Stop();

        if (TypedField.Text.Trim() == _searched)
        {
            return;
        }

        _ = SearchAsync();
    }

    private async Task SearchAsync()
    {
        var typed = TypedField.Text.Trim();
        var mine = ++_search;
        var generation = _generation;

        if (typed.Length == 0 || Corpus().Folder is not { } folder)
        {
            _forms = [];
            _searched = string.Empty;
            _ticked.Clear();
            Render();
            return;
        }

        IReadOnlyList<WrittenForm> found;
        try
        {
            found = await Task.Run(() =>
            {
                using var context = CorpusDatabase.Open(folder);
                return FindingCorrections.LikeTyped(context, typed);
            });
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            if (mine == _search && generation == _generation)
            {
                _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
                Render();
            }

            return;
        }

        if (mine != _search || generation != _generation || TypedField.Text.Trim() != typed)
        {
            return;
        }

        _status.Nothing();
        _searched = typed;
        _forms = WithThePinned(found);
        _ticked.Clear();
        foreach (var form in _forms.Where(form => (_theyAreToBeTicked && form.Text == _pinned) || WordsScreen.StartsTicked(form)))
        {
            _ticked.Add(form.Text);
        }

        _theyAreToBeTicked = false;

        Render();
    }

    private IReadOnlyList<WrittenForm> WithThePinned(IReadOnlyList<WrittenForm> found)
    {
        if (_pinned is not { } pinned)
        {
            return found;
        }

        var theOne = found.FirstOrDefault(form => form.Text == pinned)
            ?? new WrittenForm(pinned, Times: 1, Meetings: 1, Resemblance: 1);

        return [theOne, .. found.Where(form => form.Text != pinned)];
    }

    private void Render()
    {
        _drawing = true;

        try
        {
            ShowTheScopes();
            ShowTheForms();
            ShowTheSuspects();
            ShowWhatIsFixed();
            ShowTheStatus();
            RefreshSave();

            SomeUnreadText.Text = In(UiTexts.SomeMeetingsCouldNotBeRead);
            SomeUnreadText.Visibility = _held?.Unprompted.Unread.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _drawing = false;
        }
    }

    private void ShowTheScopes()
    {
        var chosen = ScopeBox.SelectedIndex;
        var places = _held?.Places ?? [];

        string[] offered =
        [
            In(UiTexts.InEveryMeeting),
            .. places.Select(place => UiTexts.OnlyIn.In(_language, DisplayFormatter.Inside([.. place.Path]))),
        ];

        ScopeBox.ItemsSource = offered;
        ScopeBox.SelectedIndex = chosen >= 0 && chosen < offered.Length ? chosen : 0;
        AutomationProperties.SetName(ScopeBox, In(UiTexts.InEveryMeeting));
    }

    private Guid? ChosenScope() =>
        ScopeBox.SelectedIndex > 0 && _held is { } held && ScopeBox.SelectedIndex - 1 < held.Places.Count
            ? held.Places[ScopeBox.SelectedIndex - 1].Node
            : null;

    private void ShowTheForms()
    {
        TheForms.Children.Clear();

        for (var position = 0; position < _forms.Count; position++)
        {
            TheForms.Children.Add(AForm(_forms[position], position));
        }

        var nothing = _searched.Length > 0 && _forms.Count == 0;
        NothingLikeItText.Text = nothing ? In(UiTexts.NothingWrittenLikeIt) : string.Empty;
        NothingLikeItText.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
    }

    private CheckBox AForm(WrittenForm form, int position)
    {
        var meetings = form.Meetings == 1
            ? In(UiTexts.OneMeeting)
            : UiTexts.MeetingsCounted.In(_language, form.Meetings);
        var count = form.Times == 1
            ? UiTexts.OnceIn.In(_language, meetings)
            : UiTexts.TimesIn.In(_language, form.Times, meetings);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.Add(new TextBlock
        {
            Text = form.Text,
            Style = Chrome("FormText"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = count,
            Style = Chrome("FormCount"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var tick = new CheckBox
        {
            Style = Chrome("FormTick"),
            Content = row,
            IsChecked = _ticked.Contains(form.Text),
        };

        AutomationProperties.SetAutomationId(tick, $"form-{position}");
        AutomationProperties.SetName(tick, DisplayFormatter.Beside(form.Text, count));
        tick.Checked += (_, _) => Ticked(form.Text, on: true);
        tick.Unchecked += (_, _) => Ticked(form.Text, on: false);

        return tick;
    }

    private void Ticked(string form, bool on)
    {
        if (_drawing)
        {
            return;
        }

        _ = on ? _ticked.Add(form) : _ticked.Remove(form);
        RefreshSave();
    }

    private void ShowTheSuspects()
    {
        TheSuspects.Children.Clear();

        var shown = _suspects.Take(WordsScreen.SuspectsShown).ToArray();
        for (var position = 0; position < shown.Length; position++)
        {
            TheSuspects.Children.Add(ASuspect(shown[position], position));
        }

        var more = _suspects.Count - shown.Length;
        MoreSuspectsText.Text = more > 0 ? UiTexts.MoreLeft.In(_language, more) : string.Empty;
        MoreSuspectsText.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;

        SuspectsCard.Visibility = shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var nothing = _held is not null && _suspects.Count == 0;
        NothingSeemsWrongText.Text = nothing ? In(UiTexts.NothingHereSeemsWrong) : string.Empty;
        NothingSeemsWrongText.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid ASuspect(SuspectWord suspect, int position)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var words = new StackPanel { Spacing = 2 };
        words.Children.Add(new TextBlock { Text = suspect.Word, Style = Chrome("SuspectText") });
        words.Children.Add(new TextBlock
        {
            Text = DisplayFormatter.Beside(
                string.Create(CultureInfo.InvariantCulture, $"{suspect.Times}×"),
                string.Create(CultureInfo.InvariantCulture, $"{suspect.LooksLike} {suspect.LooksLikeTimes}×")),
            Style = Chrome("SuspectData"),
        });
        row.Children.Add(words);

        var no = new Button { Content = In(UiTexts.ItIsNot), Style = Chrome("SuspectAnswer") };
        AutomationProperties.SetAutomationId(no, $"suspect-no-{position}");
        no.Click += (_, _) => _ = SaidItIsRightAsync(suspect);
        Grid.SetColumn(no, 1);
        row.Children.Add(no);

        var yes = new Button { Content = In(UiTexts.ItIsThatOne), Style = Chrome("SuspectAnswer") };
        AutomationProperties.SetAutomationId(yes, $"suspect-yes-{position}");
        yes.Click += (_, _) => _ = ThatOneAsync(suspect);
        Grid.SetColumn(yes, 2);
        row.Children.Add(yes);

        return row;
    }

    private void ShowWhatIsFixed()
    {
        TheFixed.Children.Clear();

        var made = _held?.Corrected ?? [];
        foreach (var fix in made.Take(WordsScreen.CorrectedShown))
        {
            var scope = fix.Under is { } node && _held is { } held && held.Paths.TryGetValue(node, out var path)
                ? UiTexts.OnlyIn.In(_language, DisplayFormatter.Inside(path))
                : In(UiTexts.InEveryMeeting);

            var one = new StackPanel { Spacing = 2 };
            one.Children.Add(new TextBlock { Text = fix.Right, Style = Chrome("FixedWord") });
            one.Children.Add(new TextBlock { Text = scope, Style = Chrome("FixedScope") });
            one.Children.Add(new TextBlock { Text = string.Join(", ", fix.Wrong), Style = Chrome("FixedForms") });
            TheFixed.Children.Add(one);
        }

        var more = made.Count - WordsScreen.CorrectedShown;
        MoreFixedText.Text = more > 0 ? UiTexts.AndMore.In(_language, more) : string.Empty;
        MoreFixedText.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowTheStatus()
    {
        StatusText.Text = _status.In(_language);
        StatusText.Visibility = _status.IsSaying ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshSave()
    {
        var saving = FormsToSave(TypedField.Text.Trim()).Length;

        SaveTheTickedButton.Content = UiTexts.SaveTheTicked.In(_language, saving);

        SaveTheTickedButton.IsEnabled = !_saving
            && TypedField.Text.Trim() == _searched
            && WordsScreen.MayBeSaved(TypedField.Text, saving);
        TypedField.IsEnabled = !_saving;
        ScopeBox.IsEnabled = !_saving;
    }

    private string[] FormsToSave(string right) => [.. _forms
        .Select(form => form.Text)
        .Where(form => _ticked.Contains(form) && !string.Equals(form, right, StringComparison.Ordinal))];

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var right = TypedField.Text.Trim();
        var forms = FormsToSave(right);

        if (_saving
            || _meeting is not { } meeting
            || Corpus().Folder is not { } folder
            || !WordsScreen.MayBeSaved(right, forms.Length))
        {
            return;
        }

        var generation = _generation;
        var scope = ChosenScope();

        Saving(true);
        _status.Nothing();
        RefreshSave();

        var saved = true;
        try
        {
            await Task.Run(() => CorrectingWords.Correct(folder, right, forms, scope, TimeProvider.System));
        }
        catch (RenderException late)
        {
            var unshown = late.Meetings.Count;

            _status.Says(
                UiTexts.SavedButNotYetShownIn,
                unshown == 1 ? In(UiTexts.OneMeeting) : UiTexts.MeetingsCounted.In(_language, unshown));
        }
        catch (ArgumentException stale)
        {
            saved = false;
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            saved = false;
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        if (generation != _generation)
        {
            return;
        }

        Saving(false);

        if (!saved)
        {
            Render();
            return;
        }

        _search++;
        _typing.Stop();
        _forms = [];
        _searched = string.Empty;
        _ticked.Clear();
        _pinned = null;
        ClearTheField();
        Render();

        await ReadAgainAsync(meeting, generation);
    }

    private async Task ReadAgainAsync(Guid meetingId, int generation)
    {
        if (Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            var held = await Task.Run(() => Read(folder, meetingId));

            if (generation == _generation)
            {
                _held = held;
                _suspects = [.. held.Unprompted.Suspects];
            }
        }
        catch (Exception unreadable) when (unreadable is MeetingStageException || ScreenFailures.Reportable(unreadable))
        {
            if (generation == _generation)
            {
                _status.KeepsWhatWasSaid(TextLine.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message));
            }
        }

        if (generation == _generation)
        {
            Render();
        }
    }

    private async Task SaidItIsRightAsync(SuspectWord suspect)
    {
        if (_saving || Corpus().Folder is not { } folder)
        {
            return;
        }

        var generation = _generation;

        try
        {
            var now = UtcTimestamp.From(TimeProvider.System.GetUtcNow());
            await Task.Run(() =>
            {
                using var context = CorpusDatabase.Open(folder);
                new CorpusSettings(context).SayItIsRight(suspect.Word, now);
            });
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (generation == _generation)
            {
                _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
                Render();
            }

            return;
        }

        if (generation != _generation)
        {
            return;
        }

        _suspects.Remove(suspect);
        Render();
    }

    private async Task ThatOneAsync(SuspectWord suspect)
    {
        if (_saving || Corpus().Folder is not { } folder)
        {
            return;
        }

        var generation = _generation;
        string written;

        try
        {
            written = await Task.Run(() =>
            {
                using var context = CorpusDatabase.Open(folder);
                return FindingCorrections.AsMostOftenWritten(context, suspect.LooksLike);
            });
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (generation == _generation)
            {
                _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
                Render();
            }

            return;
        }

        if (generation != _generation)
        {
            return;
        }

        _drawing = true;
        TypedField.Text = written;
        _drawing = false;

        await SearchAsync();
    }

    public bool MayGoBack => !_saving;

    public event EventHandler? MayGoBackChanged;

    public void GoBack()
    {
        if (_saving)
        {
            return;
        }

        Close();
        Left?.Invoke(this, EventArgs.Empty);
    }
}
