using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.UI.Dispatching;

namespace MeetingTranscriber.App.ViewModels;

public enum CardSurface
{
    Plain,
    Decision,
    Lost,
}

public sealed record MeetingRow(
    string Title,
    bool IsNamed,
    string When,
    string Status,
    bool IsRunning,
    bool IsStopped,
    string? Failure,
    IRelayCommand Open,
    IRelayCommand? Leave,
    string? AdvanceLabel,
    IRelayCommand? Advance,
    Guid Id)
{
    public bool IsUnnamed => !IsNamed;

    public bool IsPlain => !IsRunning && !IsStopped;

    public bool CanLeave => Leave is not null;
}

public sealed record WaitingRow(
    string Title,
    bool IsNamed,
    string Facts,
    string Says,
    CardSurface Surface,
    IRelayCommand? Discard,
    IAsyncRelayCommand? Keep,
    string Folder)
{
    public bool IsUnnamed => !IsNamed;

    public bool IsLost => Surface is CardSurface.Lost;

    public bool CanDiscard => Discard is not null;

    public bool CanKeep => Keep is not null;

    public bool HasAnswers => CanDiscard || CanKeep;
}

public sealed record FoundRow(string Title, bool IsNamed, string When, string Band, IRelayCommand Open, Guid Id)
{
    public bool IsUnnamed => !IsNamed;
}

public sealed partial class MeetingListViewModel(
    AppSession session,
    MeetingListService meetings,
    ClaudeCodeService claude,
    INavigationService navigation,
    IMessenger messenger,
    TimeProvider clock) : ObservableObject, INavigationAware
{
    private enum Standing
    {
        Recording,
        Saving,
        Waiting,
        Unrecoverable,
        Unreadable,
    }

    private readonly Dictionary<string, WhatSurvived> _survived = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unreadable = new(StringComparer.OrdinalIgnoreCase);
    private MeetingList _list = MeetingList.Empty;
    private IReadOnlyList<MeetingFound>? _found;
    private MeetingsWatch? _watch;
    private string? _keeping;
    private bool _read = true;
    private bool _hadCorpus;
    private bool _expandedBeforeSearch;
    private int _search;

    public ObservableCollection<WaitingRow> Waiting { get; } = [];

    public ObservableCollection<MeetingRow> Meetings { get; } = [];

    public ObservableCollection<FoundRow> Found { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSearching))]
    public partial bool IsSearching { get; private set; }

    public bool IsNotSearching => !IsSearching;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    public partial string? Empty { get; private set; }

    private Guid? SavingMeeting { get; set; }

    public void OnNavigatedTo(object? parameter)
    {
        if (!messenger.IsRegistered<SavingMeetingChanged>(this))
        {
            _hadCorpus = session.Corpus?.HoldsACorpus ?? false;
            messenger.Register<MeetingListViewModel, SavingMeetingChanged>(this, (list, saving) =>
            {
                list.SavingMeeting = saving.Meeting;
                list.Reload();
            });
        }

        if (session.Corpus?.Folder is { } folder)
        {
            var ui = DispatcherQueue.GetForCurrentThread();
            _watch = new MeetingsWatch(folder, clock);
            _watch.Changed += (_, _) => ui.TryEnqueue(() =>
            {
                var said = _read ? Status : null;
                Reload();
                Status ??= said;
            });
            _watch.Start();
        }

        Reload();
    }

    public void OnNavigatedFrom(bool goingBack)
    {
        _watch?.Dispose();
        _watch = null;
    }

    public void Reload()
    {
        Status = null;
        _list = MeetingList.Empty;
        _read = true;

        if (session.Corpus?.Folder is not { } folder)
        {
            Status = session.Text(UiTexts.TheCorpusCouldNotBeOpened, session.Corpus?.Path);
        }
        else
        {
            try
            {
                if (meetings.Read(folder) is { } list)
                {
                    _hadCorpus = true;
                    _list = list;
                }
                else if (_hadCorpus)
                {
                    Status = session.Text(UiTexts.TheCorpusCouldNotBeOpened, folder.FullName);
                }
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                Status = session.Text(UiTexts.ThatDidNotGoThrough, unreadable.Message);
                _read = false;
            }
        }

        Render();
        ReadWhatSurvived();

        if (IsSearching && SearchText.Length > 0)
        {
            _ = SearchAsync();
        }

        if (_read)
        {
            _watch?.TheListHasRead(_list.Meetings, _list.Waiting);
        }
        else
        {
            _watch?.TheListCouldNotRead();
        }
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => messenger.Send(new MeetingListExpanded(value));

    [RelayCommand]
    private void ToggleSearch()
    {
        if (IsSearching)
        {
            CloseSearch();
            return;
        }

        _expandedBeforeSearch = IsExpanded;
        IsExpanded = true;
        SearchText = string.Empty;
        IsSearching = true;
    }

    [RelayCommand]
    private void CloseSearch()
    {
        if (!IsSearching)
        {
            return;
        }

        IsSearching = false;
        SearchText = string.Empty;
        _found = null;
        _search++;
        IsExpanded = _expandedBeforeSearch;
        Render();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!IsSearching)
        {
            return;
        }

        if (value.Length == 0)
        {
            CloseSearch();
        }
        else
        {
            _ = SearchAsync();
        }
    }

    private async Task SearchAsync()
    {
        var typed = SearchText;
        var asked = ++_search;

        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            var found = await Task.Run(() => meetings.Search(folder, typed));

            if (asked == _search && IsSearching)
            {
                _found = found;
                Render();
            }
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            if (asked == _search)
            {
                Status = session.Text(UiTexts.ThatDidNotGoThrough, unreadable.Message);
            }
        }
    }

    private void Render()
    {
        if (IsSearching && _found is { } found)
        {
            Waiting.Clear();
            Meetings.Clear();
            Found.Sync([.. found.Select(one => new FoundRow(
                TitleOf(one.Meeting.Title),
                IsNamed(one.Meeting.Title),
                DisplayFormatter.When(one.Meeting),
                session.Text(BandText(one.Band)),
                OpenCommand(one.Meeting.Id),
                one.Meeting.Id))], row => row.Id);

            Empty = found.Count == 0 ? session.Text(UiTexts.NothingFound) : null;
            return;
        }

        Found.Clear();

        Waiting.Sync([.. _list.Waiting
            .Select(recording => (Recording: recording, Standing: StandingOf(recording)))
            .OrderBy(row => WaitsOnSomebody(row.Standing))
            .ThenByDescending(row => Started(row.Recording) ?? DateTimeOffset.MinValue)
            .Select(row => WaitingRowFor(row.Recording, row.Standing))], row => row.Folder);

        var drawn = _list.Waiting.Select(recording => recording.MeetingId).OfType<Guid>().ToHashSet();

        Meetings.Sync([.. _list.Meetings.Where(entry => !drawn.Contains(entry.Meeting.Id)).Select(MeetingRowFor)], row => row.Id);

        Empty = _list.Meetings.Count == 0 && _list.Waiting.Count == 0 && Status is null
            ? session.Text(UiTexts.NoMeetingsHereYet)
            : null;
    }

    private MeetingRow MeetingRowFor(MeetingAndWork entry)
    {
        var meeting = entry.Meeting.Id;
        var owed = entry.Owed;
        var saving = meeting == SavingMeeting;
        var acts = entry.MayBeTriedAgain || (owed.Next is not null && (owed.MayBeTaken || owed.MayBeLeft));

        string? label = null;
        IRelayCommand? advance = null;

        if (acts && entry.MayBeTriedAgain)
        {
            label = session.Text(UiTexts.TryAgain);
            advance = Act(root => meetings.TryAgain(root, meeting), UiTexts.ItIsInTheQueueNow);
        }
        else if (acts && owed.MayBeTaken && owed.Next is { } next)
        {
            label = session.Text(MeetingStatusFormatter.Action(next));
            advance = Act(root => meetings.Take(root, meeting), UiTexts.ItIsInTheQueueNow);
        }

        return new MeetingRow(
            TitleOf(entry.Meeting.Title),
            IsNamed(entry.Meeting.Title),
            DisplayFormatter.When(entry.Meeting),
            session.Text(saving ? UiTexts.SavingTheMeeting : MeetingStatusFormatter.Status(owed.Status)),
            !saving && owed.Status is MeetingStatus.Transcribing or MeetingStatus.Summarising,
            !saving && owed.Status is MeetingStatus.Stopped,
            owed.Failed is { } failed ? FailureText(failed) : null,
            OpenCommand(meeting),
            acts && owed.MayBeLeft ? Act(root => meetings.Decline(root, meeting), UiTexts.ItIsIgnoredForNow) : null,
            label,
            advance,
            meeting);
    }

    private WaitingRow WaitingRowFor(WaitingRecording recording, Standing standing)
    {
        var folder = recording.Folder.FullName;
        var offered = ReadThrough(recording, standing) && !string.Equals(_keeping, folder, StringComparison.OrdinalIgnoreCase);
        var title = recording.Meeting?.Title;

        var (says, surface) = standing switch
        {
            Standing.Recording => (UiTexts.ItIsBeingRecordedRightNow, CardSurface.Plain),
            Standing.Saving => (UiTexts.SavingTheMeeting, CardSurface.Plain),
            Standing.Waiting => (UiTexts.TheApplicationClosedInTheMiddleOfThisOne, CardSurface.Decision),
            Standing.Unrecoverable => (UiTexts.ThisCannotBecomeAMeeting, CardSurface.Lost),
            _ => (UiTexts.TheBlocksOfThisOneWouldNotRead, CardSurface.Lost),
        };

        return new WaitingRow(
            TitleOf(title),
            IsNamed(title),
            Facts(recording),
            session.Text(says, Because(recording)),
            surface,
            offered && WaitsOnSomebody(standing) ? new RelayCommand(() => Discard(folder)) : null,
            offered && _keeping is null && standing is Standing.Waiting ? new AsyncRelayCommand(() => KeepAsync(folder)) : null,
            folder);
    }

    private Standing StandingOf(WaitingRecording recording) =>
        recording.BeingSaved || (recording.MeetingId is { } meeting && meeting == SavingMeeting) ? Standing.Saving
        : recording.Running ? Standing.Recording
        : recording.Unrecoverable is not null ? Standing.Unrecoverable
        : _unreadable.Contains(recording.Folder.FullName) ? Standing.Unreadable
        : Standing.Waiting;

    private static bool WaitsOnSomebody(Standing standing) =>
        standing is Standing.Waiting or Standing.Unrecoverable or Standing.Unreadable;

    private static bool MayBeReadThrough(Standing standing) => standing is Standing.Waiting or Standing.Unrecoverable;

    private bool ReadThrough(WaitingRecording recording, Standing standing) => !MayBeReadThrough(standing)
        || _survived.ContainsKey(recording.Folder.FullName)
        || _unreadable.Contains(recording.Folder.FullName);

    private static DateTimeOffset? Started(WaitingRecording recording) =>
        recording.Meeting?.StartedAt.Value ?? recording.Spooled.Card?.StartedAt.Value;

    private async void ReadWhatSurvived()
    {
        var unread = _list.Waiting
            .Where(recording => MayBeReadThrough(StandingOf(recording)) && _asked.Add(recording.Folder.FullName))
            .ToList();

        foreach (var recording in unread)
        {
            var survived = await Task.Run(() =>
            {
                try
                {
                    return recording.Read();
                }
                catch (Exception)
                {
                    return null;
                }
            });

            if (survived is null)
            {
                _unreadable.Add(recording.Folder.FullName);
            }
            else
            {
                _survived[recording.Folder.FullName] = survived;
            }

            Render();
        }
    }

    private string Facts(WaitingRecording recording)
    {
        var line = new List<string>();

        if ((recording.Meeting?.StartedAt ?? recording.Spooled.Card?.StartedAt) is { } began)
        {
            line.Add(DisplayFormatter.At(began));
        }

        if (_survived.GetValueOrDefault(recording.Folder.FullName) is { } survived)
        {
            line.Add(DisplayFormatter.Long(survived.Length));
        }

        line.Add(string.Create(CultureInfo.InvariantCulture, $"{recording.Bytes / 1024d / 1024d:0.0} MB"));

        return DisplayFormatter.Beside([.. line]);
    }

    private string? Because(WaitingRecording recording) =>
        recording.Unrecoverable is { } reason ? session.Text(ReasonText(reason.Why), [.. reason.Says]) : null;

    private static UiText ReasonText(WhyNotAMeeting why) => why switch
    {
        WhyNotAMeeting.NothingSaysWhichMeetingItIs => UiTexts.NothingHereSaysWhichMeetingItIs,
        WhyNotAMeeting.WhatItSaysAboutItselfCannotBeRead => UiTexts.WhatItSaysAboutItselfCannotBeRead,
        WhyNotAMeeting.ItIsInAnotherMeetingsFolder => UiTexts.ItIsInAnotherMeetingsFolder,
        WhyNotAMeeting.ThisCorpusHasNoSuchMeeting => UiTexts.ThisCorpusHasNoSuchMeeting,
        _ => UiTexts.NotAllOfItsSourcesAreHere,
    };

    private static UiText BandText(SearchBand band) => band switch
    {
        SearchBand.Filing => UiTexts.FoundInTheFiling,
        SearchBand.Summary => UiTexts.FoundInTheSummary,
        SearchBand.Transcript => UiTexts.TheTranscript,
        _ => UiTexts.FoundAlike,
    };

    private string FailureText(JobFailure failed) =>
        failed is JobFailure.MemoryFileInTheWay && claude.MemoryFileInTheWay() is { } inTheWay
            ? session.Text(UiTexts.NotSentMoveThisMemoryFile, inTheWay.FullName)
            : session.Text(MeetingStatusFormatter.Failed(failed));

    private string TitleOf(string? title) => IsNamed(title) ? title! : session.Text(UiTexts.AMeetingNobodyHasNamed);

    private static bool IsNamed(string? title) => !string.IsNullOrWhiteSpace(title);

    private RelayCommand OpenCommand(Guid meeting) => new(() => navigation.NavigateTo<MeetingDetailViewModel>(meeting));

    private RelayCommand Act(Action<DirectoryInfo> act, UiText done) => new(() => Answer(root =>
    {
        act(root);
        return done;
    }));

    private void Discard(string folder) => Answer(root =>
        meetings.Discard(root, folder) ? UiTexts.TheRecordingIsGone : UiTexts.ThatIsNoLongerHowItWas);

    private void Answer(Func<DirectoryInfo, UiText> act)
    {
        if (Root() is not { } root)
        {
            return;
        }

        string said;

        try
        {
            said = session.Text(act(root));
        }
        catch (MeetingStageException)
        {
            said = session.Text(UiTexts.ThatIsNoLongerHowItWas);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            said = session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        Reload();
        Status ??= _keeping is null ? said : session.Text(UiTexts.TheRecordingIsBeingKept);
    }

    private async Task KeepAsync(string folder)
    {
        if (_keeping is not null || Root() is not { } root)
        {
            return;
        }

        _keeping = folder;
        Status = session.Text(UiTexts.TheRecordingIsBeingKept);
        Render();

        string said;

        try
        {
            said = session.Text(await Task.Run(() => meetings.Keep(root, folder)) ? UiTexts.ItIsAMeetingNow : UiTexts.ThatIsNoLongerHowItWas);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            said = session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
        }
        finally
        {
            _keeping = null;
        }

        Reload();
        Status ??= said;
    }

    private DirectoryInfo? Root()
    {
        if (session.Corpus?.Folder is { } folder)
        {
            return folder;
        }

        Status = session.Text(UiTexts.TheCorpusCouldNotBeOpened, session.Corpus?.Path);
        return null;
    }
}
