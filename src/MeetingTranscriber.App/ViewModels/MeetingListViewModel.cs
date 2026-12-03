using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;
using MeetingTranscriber.Recording.Recovery;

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

    public string OpenId => $"meeting-{Id}";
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

    public string OpenId => $"found-{Id}";
}

public sealed partial class MeetingListViewModel : ObservableObject, INavigationAware
{
    private enum Standing
    {
        Recording,
        Saving,
        Waiting,
        Unrecoverable,
        Unreadable,
    }

    private readonly AppSession _session;
    private readonly IMeetingListService _meetings;
    private readonly ILabelService _labels;
    private readonly IClaudeCodeService _claude;
    private readonly INavigationService _navigation;
    private readonly IMessenger _messenger;
    private readonly INotificationService _notifications;
    private readonly CommandGuard _guard;
    private readonly Dictionary<string, SurvivingRecording> _survived = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unreadable = new(StringComparer.OrdinalIgnoreCase);
    private MeetingList _list = MeetingList.Empty;
    private IReadOnlyList<MeetingFound>? _found;
    private IReadOnlyList<(Guid Id, string Says, int Meetings)> _foundLabels = [];
    private MeetingsWatch? _watch;
    private string? _keeping;
    private string? _whyNotRead;
    private bool _read = true;
    private bool _hadCorpus;
    private bool _expandedBeforeSearch;
    private int _search;
    private Guid? _savingMeeting;

    public MeetingListViewModel(
        AppSession session,
        IMeetingListService meetings,
        ILabelService labels,
        IClaudeCodeService claude,
        INavigationService navigation,
        IMessenger messenger,
        INotificationService notifications,
        CommandGuard guard)
    {
        _session = session;
        _meetings = meetings;
        _labels = labels;
        _claude = claude;
        _navigation = navigation;
        _messenger = messenger;
        _notifications = notifications;
        _guard = guard;
        _hadCorpus = session.Corpus?.HoldsACorpus ?? false;

        messenger.Register<MeetingListViewModel, SavingMeetingChanged>(this, (list, saving) =>
        {
            list._savingMeeting = saving.Meeting;
            list.Reload();
        });
    }

    public ObservableCollection<WaitingRow> Waiting { get; } = [];

    public ObservableCollection<MeetingRow> Meetings { get; } = [];

    public ObservableCollection<FoundRow> Found { get; } = [];

    public ObservableCollection<LabelChip> FoundLabels { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandLabel), nameof(ExpandGlyph))]
    public partial bool IsExpanded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSearching), nameof(SearchLabel), nameof(SearchGlyph))]
    public partial bool IsSearching { get; private set; }

    public bool IsNotSearching => !IsSearching;

    public string SearchLabel => IsSearching ? "Meetings_CloseTheSearch".GetLocalized() : "Meetings_SearchTheMeetings".GetLocalized();

    public string SearchGlyph => IsSearching ? "" : "";

    public string ExpandLabel => IsExpanded ? "Meetings_BringTheMeetingsBackDown".GetLocalized() : "Meetings_OpenTheMeetingsWhole".GetLocalized();

    public string ExpandGlyph => IsExpanded ? "" : "";

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Empty { get; private set; } = string.Empty;

    public void OnNavigatedTo(object? parameter)
    {
        if (_session.Corpus?.Folder is { } folder)
        {
            var ui = DispatcherQueue.GetForCurrentThread();
            _watch = _meetings.Watch(folder);
            _watch.Changed += (_, _) => ui.TryEnqueue(Reload);
            _watch.Start();
        }

        Reload();
    }

    public void OnNavigatedFrom(bool goingBack)
    {
        _watch?.Dispose();
        _watch = null;
    }

    private void Reload()
    {
        _whyNotRead = null;
        _list = MeetingList.Empty;
        _read = true;

        if (_session.Corpus?.Folder is not { } folder)
        {
            _whyNotRead = "Recorder_ChangeWhereTheCorpusIsFromSettings".GetLocalized();
        }
        else
        {
            try
            {
                if (_meetings.Read(folder) is { } list)
                {
                    _hadCorpus = true;
                    _list = list;
                }
                else if (_hadCorpus)
                {
                    _whyNotRead = "Common_TheCorpusCouldNotBeOpened".GetLocalized(folder.FullName);
                }
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                _whyNotRead = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
                _read = false;
            }
        }

        Render();
        _ = ReadWhatSurvivedAsync();

        if (IsSearching && SearchText.Length > 0)
        {
            _ = SearchAsync();
        }

        if (_read)
        {
            _watch?.Seen(_list.Meetings, _list.Waiting);
        }
        else
        {
            _watch?.Forget();
        }
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => _messenger.Send(new MeetingListExpanded(value));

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

        if (_session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            var found = await Task.Run(() => _meetings.Search(folder, typed));
            var labels = await Task.Run(() => _labels.All(folder));
            var types = await Task.Run(() => _labels.Types(folder));

            if (asked == _search && IsSearching)
            {
                _found = found;

                // The projects and the types it names, the most used first.
                _foundLabels = [.. labels
                    .Where(use => use.Path.Matches(typed))
                    .Select(use => (use.Path.Deepest.Id, DisplayFormatter.Inside([.. use.Path.Names]), use.Meetings))
                    .Concat(types
                        .Where(use => use.Matches(typed))
                        .Select(use => (use.Id, DisplayFormatter.Tagged(use.Name), use.Meetings)))
                    .OrderByDescending(use => use.Item3)];
                Render();
            }
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            if (asked == _search)
            {
                _notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message));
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
                BandText(one.Band),
                OpenCommand(one.Meeting.Id),
                one.Meeting.Id))], row => row.Id);

            FoundLabels.Clear();
            foreach (var (label, says, _) in _foundLabels)
            {
                FoundLabels.Add(new LabelChip(label, says, new RelayCommand(() => _navigation.NavigateTo<LabelViewModel>(label))));
            }

            Empty = found.Count == 0 && _foundLabels.Count == 0 ? "Meetings_NothingFound".GetLocalized() : string.Empty;
            return;
        }

        Found.Clear();
        FoundLabels.Clear();

        Waiting.Sync([.. _list.Waiting
            .Select(recording => (Recording: recording, Standing: StandingOf(recording)))
            .OrderBy(row => IsAwaitingUser(row.Standing))
            .ThenByDescending(row => Started(row.Recording) ?? DateTimeOffset.MinValue)
            .Select(row => WaitingRowFor(row.Recording, row.Standing))], row => row.Folder);

        var drawn = _list.Waiting.Select(recording => recording.MeetingId).OfType<Guid>().ToHashSet();

        Meetings.Sync([.. _list.Meetings.Where(entry => !drawn.Contains(entry.Meeting.Id)).Select(MeetingRowFor)], row => row.Id);

        Empty = _whyNotRead ?? (_list.Meetings.Count == 0 && _list.Waiting.Count == 0 ? "Meetings_NoMeetingsHereYet".GetLocalized() : string.Empty);
    }

    private MeetingRow MeetingRowFor(MeetingWithProgress entry)
    {
        var meeting = entry.Meeting.Id;
        var owed = entry.Owed;
        var saving = meeting == _savingMeeting;
        var acts = entry.MayBeTriedAgain || (owed.Next is not null && (owed.CanStart || owed.CanDecline));

        // Trying again or taking the next stage queues work; a transcription sends the audio to
        // Deepgram and spends credits, and this press is the approval.
        string? label = null;
        IRelayCommand? advance = null;

        if (acts && entry.MayBeTriedAgain)
        {
            label = "Common_TryAgain".GetLocalized();
            advance = Act(root => _meetings.TryAgain(root, meeting), "Meetings_ItIsInTheQueueNow".GetLocalized());
        }
        else if (acts && owed.CanStart && owed.Next is { } next)
        {
            label = MeetingStatusFormatter.Action(next);
            advance = Act(root => _meetings.Take(root, meeting), "Meetings_ItIsInTheQueueNow".GetLocalized());
        }

        return new MeetingRow(
            TitleOf(entry.Meeting.Title),
            IsNamed(entry.Meeting.Title),
            DisplayFormatter.When(entry.Meeting),
            saving ? "Recorder_SavingTheMeeting".GetLocalized() : MeetingStatusFormatter.Status(owed.Status),
            !saving && owed.Status is MeetingStatus.Transcribing or MeetingStatus.Summarising,
            !saving && owed.Status is MeetingStatus.Stopped,
            owed.Failed is { } failed ? FailureText(failed) : null,
            OpenCommand(meeting),
            acts && owed.CanDecline ? Act(root => _meetings.Decline(root, meeting), "Meetings_ItIsIgnoredForNow".GetLocalized()) : null,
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
            Standing.Recording => ("Meetings_ItIsBeingRecordedRightNow".GetLocalized(), CardSurface.Plain),
            Standing.Saving => ("Recorder_SavingTheMeeting".GetLocalized(), CardSurface.Plain),
            Standing.Waiting => ("Meetings_TheApplicationClosedInTheMiddleOfThisOne".GetLocalized(), CardSurface.Decision),
            Standing.Unrecoverable => ("Meetings_ThisCannotBecomeAMeeting".GetLocalized(), CardSurface.Lost),
            _ => ("Meetings_TheBlocksOfThisOneWouldNotRead".GetLocalized(), CardSurface.Lost),
        };

        return new WaitingRow(
            TitleOf(title),
            IsNamed(title),
            Facts(recording, standing),
            string.Format(CultureInfo.CurrentCulture, says, Because(recording)),
            surface,
            offered && IsAwaitingUser(standing) ? new RelayCommand(() => Discard(folder)) : null,
            offered && _keeping is null && standing is Standing.Waiting ? new AsyncRelayCommand(() => _guard.RunAsync(() => KeepAsync(folder))) : null,
            folder);
    }

    private Standing StandingOf(WaitingRecording recording) =>
        recording.BeingSaved || (recording.MeetingId is { } meeting && meeting == _savingMeeting) ? Standing.Saving
        : recording.Running ? Standing.Recording
        : recording.Unrecoverable is not null ? Standing.Unrecoverable
        : _unreadable.Contains(recording.Folder.FullName) ? Standing.Unreadable
        : Standing.Waiting;

    private static bool IsAwaitingUser(Standing standing) =>
        standing is Standing.Waiting or Standing.Unrecoverable or Standing.Unreadable;

    private static bool MayBeReadThrough(Standing standing) => standing is Standing.Waiting or Standing.Unrecoverable;

    private bool ReadThrough(WaitingRecording recording, Standing standing) => !MayBeReadThrough(standing)
        || _survived.ContainsKey(recording.Folder.FullName)
        || _unreadable.Contains(recording.Folder.FullName);

    private static DateTimeOffset? Started(WaitingRecording recording) =>
        recording.Meeting?.StartedAt.Value ?? recording.Spooled.Card?.StartedAt.Value;

    // A recording the app closed in the middle of is read through once, off the UI thread, for its length.
    private async Task ReadWhatSurvivedAsync()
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

    private string Facts(WaitingRecording recording, Standing standing)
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

        // The size is read once per reload, so a recording still growing would show a stale one.
        if (standing is not (Standing.Recording or Standing.Saving))
        {
            line.Add(string.Create(CultureInfo.InvariantCulture, $"{recording.Bytes / 1024d / 1024d:0.0} MB"));
        }

        return DisplayFormatter.Beside([.. line]);
    }

    private string? Because(WaitingRecording recording) =>
        recording.Unrecoverable is { } reason ? string.Format(CultureInfo.CurrentCulture, ReasonText(reason.Why), [.. reason.Says]) : null;

    private static string ReasonText(NotAMeetingReason why) => why switch
    {
        NotAMeetingReason.NoMeetingId => "Meetings_NothingHereSaysWhichMeetingItIs".GetLocalized(),
        NotAMeetingReason.UnreadableCard => "Meetings_WhatItSaysAboutItselfCannotBeRead".GetLocalized(),
        NotAMeetingReason.InAnotherMeetingsFolder => "Meetings_ItIsInAnotherMeetingsFolder".GetLocalized(),
        NotAMeetingReason.UnknownMeeting => "Meetings_ThisCorpusHasNoSuchMeeting".GetLocalized(),
        _ => "Meetings_NotAllOfItsSourcesAreHere".GetLocalized(),
    };

    private static string BandText(SearchBand band) => band switch
    {
        SearchBand.Title => "Meetings_FoundInTheTitle".GetLocalized(),
        SearchBand.Filing => "Meetings_FoundInTheFiling".GetLocalized(),
        SearchBand.Summary => "Meetings_FoundInTheSummary".GetLocalized(),
        SearchBand.Transcript => "Meeting_TheTranscript".GetLocalized(),
        _ => "Meetings_FoundAlike".GetLocalized(),
    };

    private string FailureText(JobFailure failed) =>
        failed is JobFailure.MemoryFileInTheWay && _claude.MemoryFileInTheWay() is { } inTheWay
            ? "Meetings_NotSentMoveThisMemoryFile".GetLocalized(inTheWay.FullName)
            : MeetingStatusFormatter.Failed(failed);

    private string TitleOf(string? title) => IsNamed(title) ? title! : "Common_AMeetingNobodyHasNamed".GetLocalized();

    private static bool IsNamed(string? title) => !string.IsNullOrWhiteSpace(title);

    private RelayCommand OpenCommand(Guid meeting) => new(() => _navigation.NavigateTo<MeetingDetailViewModel>(meeting));

    private RelayCommand Act(Action<DirectoryInfo> act, string done) => new(() => Answer(root =>
    {
        act(root);
        return true;
    }, done));

    // Deletes what was recorded of a meeting the app closed in the middle of; it cannot be recorded again.
    private void Discard(string folder) => Answer(root => _meetings.Discard(root, folder), "Meetings_TheRecordingIsGone".GetLocalized());

    private void Answer(Func<DirectoryInfo, bool> act, string done)
    {
        if (Root() is not { } root)
        {
            return;
        }

        try
        {
            Said(act(root), done);
        }
        catch (MeetingStageException)
        {
            Said(false, done);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        Reload();
    }

    private async Task KeepAsync(string folder)
    {
        if (_keeping is not null || Root() is not { } root)
        {
            return;
        }

        _keeping = folder;
        _notifications.Info("Meetings_TheRecordingIsBeingKept".GetLocalized());
        Render();

        try
        {
            Said(await Task.Run(() => _meetings.Keep(root, folder)), "Meetings_ItIsAMeetingNow".GetLocalized());
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }
        finally
        {
            _keeping = null;
        }

        Reload();
    }

    private void Said(bool done, string success)
    {
        if (done)
        {
            _notifications.Success(success);
        }
        else
        {
            _notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
        }
    }

    private DirectoryInfo? Root()
    {
        if (_session.Corpus?.Folder is { } folder)
        {
            return folder;
        }

        _notifications.Error("Common_TheCorpusCouldNotBeOpened".GetLocalized(_session.Corpus?.Path));
        return null;
    }
}
