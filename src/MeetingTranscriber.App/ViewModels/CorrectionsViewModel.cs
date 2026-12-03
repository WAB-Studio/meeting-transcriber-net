using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class WrittenFormItem(string text, string count, bool ticked, Action<WrittenFormItem> onTicked) : ObservableObject
{
    public string Text { get; } = text;

    public string Count { get; } = count;

    [ObservableProperty]
    public partial bool IsTicked { get; set; } = ticked;

    partial void OnIsTickedChanged(bool value) => onTicked(this);
}

public sealed record SuspectItem(string Word, string Data, IAsyncRelayCommand ItIsRight, IAsyncRelayCommand ItIsThatOne);

public sealed record FixedItem(string Right, string Scope, string Forms);

public sealed record CorrectionTarget(Guid Meeting, string? AsWritten);

public sealed partial class CorrectionsViewModel(AppSession session, ICorrectionService words, INotificationService notifications, CommandGuard guard)
    : ObservableObject, INavigationAware
{
    private const double TickedAtFirst = 0.8;
    private const int SuspectsShown = 3;
    private const int CorrectedShown = 3;
    private static readonly TimeSpan AfterTyping = TimeSpan.FromMilliseconds(400);

    private readonly HashSet<string> _ticked = new(StringComparer.Ordinal);
    private Guid? _meeting;
    private MeetingWords? _held;
    private IReadOnlyList<WrittenForm> _forms = [];
    private List<SuspectWord> _suspects = [];
    private string _searched = string.Empty;
    private string? _pinned;
    private bool _tickThePinned;
    private bool _quiet;
    private int _generation;
    private int _search;
    private CancellationTokenSource? _typing;

    public ObservableCollection<WrittenFormItem> Forms { get; } = [];

    public ObservableCollection<SuspectItem> Suspects { get; } = [];

    public ObservableCollection<FixedItem> Fixed { get; } = [];

    [ObservableProperty]
    public partial string Typed { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string>? Scopes { get; private set; }

    [ObservableProperty]
    public partial int ScopeIndex { get; set; }

    [ObservableProperty]
    public partial string? WhichMeeting { get; private set; }

    [ObservableProperty]
    public partial string Unreadable { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string NothingLikeIt { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string NothingSeemsWrong { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SomeUnread { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string MoreSuspects { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string MoreFixed { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSuspects { get; private set; }

    [ObservableProperty]
    public partial string? SaveLabel { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsSaving { get; private set; }

    public bool IsIdle => !IsSaving;

    private bool CanSave => !IsSaving && Typed.Trim() is { Length: > 0 } right && right == _searched && FormsToSave(right).Length > 0;

    public void OnNavigatedTo(object? parameter)
    {
        var (meeting, asWritten) = (CorrectionTarget)parameter!;
        Reset();
        _meeting = meeting;
        var asked = string.IsNullOrWhiteSpace(asWritten) ? null : asWritten.Trim();

        if (asked is not null)
        {
            SetTyped(asked);
        }

        Render();
        _ = LoadAsync(_generation, asked);
    }

    public bool CanNavigateFrom() => !IsSaving;

    public void OnNavigatedFrom(bool goingBack)
    {
        Reset();
        _meeting = null;
        WhichMeeting = null;
        Render();
    }


    partial void OnTypedChanged(string value)
    {
        UpdateSave();

        if (!_quiet)
        {
            _ = SearchAfterTypingAsync();
        }
    }

    private void Reset()
    {
        _generation++;
        _search++;
        _typing?.Cancel();
        _held = null;
        _forms = [];
        _searched = string.Empty;
        _suspects = [];
        _ticked.Clear();
        _pinned = null;
        _tickThePinned = false;
        Unreadable = string.Empty;
        IsSaving = false;
        SetTyped(string.Empty);
    }

    private void SetTyped(string value)
    {
        _quiet = true;
        Typed = value;
        _quiet = false;
    }

    private async Task LoadAsync(int generation, string? asked)
    {
        if (_meeting is not { } meeting || session.Corpus?.Folder is not { } folder)
        {
            Unreadable = "Common_TheCorpusCouldNotBeOpened".GetLocalized(session.Corpus?.Path);
            return;
        }

        try
        {
            var held = await Task.Run(() => words.Read(folder, meeting));

            if (generation != _generation)
            {
                return;
            }

            _held = held;
            _suspects = [.. held.Unprompted.Suspects];
            WhichMeeting = DisplayFormatter.Which(held.Meeting);

            if (asked is not null)
            {
                if (held.AlreadyWrittenByACorrection.Contains(asked))
                {
                    notifications.Info("Corrections_AlreadyCorrected".GetLocalized());
                }
                else
                {
                    _pinned = asked;
                    _tickThePinned = true;
                    Render();
                    await SearchAsync();
                    return;
                }
            }
        }
        catch (Exception unreadable) when (generation == _generation
            && (unreadable is MeetingStageException || ScreenFailures.Reportable(unreadable)))
        {
            Unreadable = unreadable is MeetingStageException
                ? "Common_ThatIsNoLongerHowItWas".GetLocalized()
                : "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
        }

        if (generation == _generation)
        {
            Render();
        }
    }

    private async Task SearchAfterTypingAsync()
    {
        _typing?.Cancel();
        var typing = _typing = new CancellationTokenSource();

        try
        {
            await Task.Delay(AfterTyping, typing.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        if (Typed.Trim() != _searched)
        {
            await SearchAsync();
        }
    }

    private async Task SearchAsync()
    {
        var typed = Typed.Trim();
        var mine = ++_search;
        var generation = _generation;

        if (typed.Length == 0 || session.Corpus?.Folder is not { } folder)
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
            found = await Task.Run(() => words.LikeTyped(folder, typed));
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            if (mine == _search && generation == _generation)
            {
                notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message));
            }

            return;
        }

        if (mine != _search || generation != _generation || Typed.Trim() != typed)
        {
            return;
        }

        _searched = typed;
        _forms = WithThePinned(found);
        _ticked.Clear();
        _ticked.UnionWith(_forms
            .Where(form => (_tickThePinned && form.Text == _pinned) || form.Resemblance >= TickedAtFirst)
            .Select(form => form.Text));
        _tickThePinned = false;
        Render();
    }

    private IReadOnlyList<WrittenForm> WithThePinned(IReadOnlyList<WrittenForm> found)
    {
        if (_pinned is not { } pinned)
        {
            return found;
        }

        var theOne = found.FirstOrDefault(form => form.Text == pinned) ?? new WrittenForm(pinned, Times: 1, Meetings: 1, Resemblance: 1);
        return [theOne, .. found.Where(form => form.Text != pinned)];
    }

    private void Render()
    {
        var places = _held?.Places ?? [];
        var chosen = ScopeIndex;
        Scopes = ["Corrections_InEveryMeeting".GetLocalized(), .. places.Select(place => "Corrections_OnlyIn".GetLocalized(DisplayFormatter.Inside([.. place.Path])))];
        ScopeIndex = chosen > 0 && chosen < Scopes.Count ? chosen : 0;

        Forms.Clear();
        foreach (var form in _forms)
        {
            Forms.Add(new WrittenFormItem(form.Text, Counted(form), _ticked.Contains(form.Text), OnTicked));
        }

        NothingLikeIt = _searched.Length > 0 && _forms.Count == 0 ? "Corrections_NothingWrittenLikeIt".GetLocalized() : string.Empty;

        Suspects.Clear();
        foreach (var suspect in _suspects.Take(SuspectsShown))
        {
            Suspects.Add(new SuspectItem(
                suspect.Word,
                DisplayFormatter.Beside(
                    string.Create(CultureInfo.InvariantCulture, $"{suspect.Times}×"),
                    string.Create(CultureInfo.InvariantCulture, $"{suspect.LooksLike} {suspect.LooksLikeTimes}×")),
                new AsyncRelayCommand(() => guard.RunAsync(() => SayItIsRightAsync(suspect))),
                new AsyncRelayCommand(() => guard.RunAsync(() => ItIsThatOneAsync(suspect)))));
        }

        HasSuspects = Suspects.Count > 0;
        MoreSuspects = _suspects.Count > SuspectsShown ? "Corrections_MoreLeft".GetLocalized(_suspects.Count - SuspectsShown) : string.Empty;
        NothingSeemsWrong = _held is not null && _suspects.Count == 0 ? "Corrections_NothingHereSeemsWrong".GetLocalized() : string.Empty;
        SomeUnread = _held?.Unprompted.Unread.Count > 0 ? "Corrections_SomeMeetingsCouldNotBeRead".GetLocalized() : string.Empty;

        var made = (_held?.Made ?? [])
            .GroupBy(correction => (correction.CorrectText, correction.NodeId))
            .OrderByDescending(group => group.Max(correction => correction.CreatedAt))
            .ThenBy(group => group.Key.CorrectText, StringComparer.Ordinal)
            .ToList();

        Fixed.Clear();
        foreach (var fix in made.Take(CorrectedShown))
        {
            Fixed.Add(new FixedItem(
                fix.Key.CorrectText,
                fix.Key.NodeId is { } node && _held!.Paths.TryGetValue(node, out var path)
                    ? "Corrections_OnlyIn".GetLocalized(DisplayFormatter.Inside(path))
                    : "Corrections_InEveryMeeting".GetLocalized(),
                string.Join(", ", fix.Select(correction => correction.WrongText).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))));
        }

        MoreFixed = made.Count > CorrectedShown ? "Corrections_AndMore".GetLocalized(made.Count - CorrectedShown) : string.Empty;
        UpdateSave();
    }

    private string Counted(WrittenForm form)
    {
        var meetings = form.Meetings == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(form.Meetings);
        return form.Times == 1 ? "Corrections_OnceIn".GetLocalized(meetings) : "Corrections_TimesIn".GetLocalized(form.Times, meetings);
    }

    private void OnTicked(WrittenFormItem form)
    {
        _ = form.IsTicked ? _ticked.Add(form.Text) : _ticked.Remove(form.Text);
        UpdateSave();
    }

    private void UpdateSave()
    {
        SaveLabel = "Corrections_SaveTheTicked".GetLocalized(FormsToSave(Typed.Trim()).Length);
        SaveCommand.NotifyCanExecuteChanged();
    }

    private string[] FormsToSave(string right) =>
        [.. _forms.Select(form => form.Text).Where(form => _ticked.Contains(form) && !string.Equals(form, right, StringComparison.Ordinal))];

    private Guid? ChosenScope() =>
        ScopeIndex > 0 && _held is { } held && ScopeIndex - 1 < held.Places.Count ? held.Places[ScopeIndex - 1].Node : null;

    // Corrections are stored apart and the meetings they touch are rendered again; the paid
    // deepgram.json is never written to.
    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => guard.RunAsync(async () =>
    {
        var right = Typed.Trim();
        var forms = FormsToSave(right);

        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var generation = _generation;
        var scope = ChosenScope();

        IsSaving = true;
        UpdateSave();

        var saved = true;
        try
        {
            await Task.Run(() => words.Correct(folder, right, forms, scope));
        }
        catch (RenderException late)
        {
            var unshown = late.Meetings.Count;
            notifications.Warning("Corrections_SavedButNotYetShownIn".GetLocalized(unshown == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(unshown)));
        }
        catch (ArgumentException)
        {
            saved = false;
            notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            saved = false;
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }
        finally
        {
            if (generation == _generation)
            {
                IsSaving = false;
            }
        }

        if (generation != _generation)
        {
            return;
        }

        if (saved)
        {
            _search++;
            _typing?.Cancel();
            _forms = [];
            _searched = string.Empty;
            _ticked.Clear();
            _pinned = null;
            SetTyped(string.Empty);
        }

        Render();

        if (saved)
        {
            await LoadAsync(generation, null);
        }
    });

    private async Task SayItIsRightAsync(SuspectWord suspect)
    {
        if (IsSaving || session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var generation = _generation;

        try
        {
            await Task.Run(() => words.AddCorrectSpelling(folder, suspect.Word));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (generation == _generation)
            {
                notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
            }

            return;
        }

        if (generation == _generation)
        {
            _suspects.Remove(suspect);
            Render();
        }
    }

    private async Task ItIsThatOneAsync(SuspectWord suspect)
    {
        if (IsSaving || session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var generation = _generation;
        string written;

        try
        {
            written = await Task.Run(() => words.MostCommonSpelling(folder, suspect.LooksLike));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            if (generation == _generation)
            {
                notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
            }

            return;
        }

        if (generation == _generation)
        {
            SetTyped(written);
            await SearchAsync();
        }
    }
}
