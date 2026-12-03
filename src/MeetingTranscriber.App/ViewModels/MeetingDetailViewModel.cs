using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.UI.Dispatching;

namespace MeetingTranscriber.App.ViewModels;

public sealed record SpokenLine(string Heading, string Text);

public sealed record LeftSection(string Title, string Count, IReadOnlyList<LeftItem> Things);

public sealed partial class LeftItem(string says, string at, IReadOnlyList<SpokenLine> around, Action goTo) : ObservableObject
{
    public string Says { get; } = says;

    public string At { get; } = at;

    public IReadOnlyList<SpokenLine> Around { get; } = around;

    [ObservableProperty]
    public partial bool IsUnfolded { get; private set; }

    [RelayCommand]
    private void Open()
    {
        goTo();
        IsUnfolded = !IsUnfolded;
    }
}

public sealed record TranscriptLine(
    string Who, string At, string Text, IReadOnlyList<CorrectionMark> Marks, IRelayCommand GoTo, IRelayCommand<string?> Correct);

public sealed record FiledPlace(string Name, IRelayCommand Open);

public sealed record CorrectionRow(string Before, string After, string? Times);

public sealed partial class MeetingDetailViewModel : ObservableObject, INavigationAware
{
    private readonly AppSession _session;
    private readonly IMeetingDetailService _meetings;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly CommandGuard _guard;
    private readonly DispatcherQueueTimer _workWatch;
    private Guid? _meeting;
    private MeetingDetail? _detail;
    private string _name = string.Empty;
    private string? _unreadable;
    private bool _askingTheWork;

    public MeetingDetailViewModel(
        AppSession session,
        IMeetingDetailService meetings,
        INavigationService navigation,
        IDialogService dialogs,
        INotificationService notifications,
        PlayerViewModel player,
        CommandGuard guard)
    {
        _session = session;
        _meetings = meetings;
        _navigation = navigation;
        _dialogs = dialogs;
        _notifications = notifications;
        _guard = guard;
        Player = player;
        _workWatch = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _workWatch.Interval = TimeSpan.FromSeconds(2);
        _workWatch.Tick += (_, _) => _ = AskTheWorkAsync();
    }

    public PlayerViewModel Player { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTheName), nameof(ShowsTheNameNobodyGave), nameof(IsNotRenaming))]
    public partial bool IsRenaming { get; private set; }

    public bool IsNotRenaming => !IsRenaming;

    [ObservableProperty]
    public partial string TypedName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTheName), nameof(ShowsTheNameNobodyGave))]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTheName), nameof(ShowsTheNameNobodyGave))]
    public partial bool IsNamed { get; private set; }

    public bool ShowsTheName => !IsRenaming && IsNamed;

    public bool ShowsTheNameNobodyGave => !IsRenaming && !IsNamed;

    [ObservableProperty]
    public partial bool MayBeRenamed { get; private set; }

    public string DataLine
    {
        get
        {
            var when = _detail is { } detail ? DisplayFormatter.When(detail.Read.Meeting) : string.Empty;
            var status = _unreadable ?? (_detail is { } read ? MeetingStatusFormatter.Status(read.Read.Progress.Status) : string.Empty);
            return when.Length == 0 ? status : status.Length == 0 ? when : DisplayFormatter.Beside(when, status);
        }
    }

    [ObservableProperty]
    public partial bool IsTranscribed { get; private set; }

    [ObservableProperty]
    public partial bool IsSummarised { get; private set; }

    [ObservableProperty]
    public partial string? TranscribedBy { get; private set; }

    [ObservableProperty]
    public partial string? SummarisedBy { get; private set; }

    [ObservableProperty]
    public partial string SummaryFailed { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> Summaries { get; private set; } = [];

    [ObservableProperty]
    public partial int ShownSummary { get; set; }

    [ObservableProperty]
    public partial string Abstract { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Body { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasAbstract { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<LeftSection> Sections { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<TranscriptLine> Transcript { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsWorkUnderWay { get; private set; }

    [ObservableProperty]
    public partial bool IsWorkRunning { get; private set; }

    [ObservableProperty]
    public partial bool IsWorkWaiting { get; private set; }

    [ObservableProperty]
    public partial string? WorkStatus { get; private set; }

    [ObservableProperty]
    public partial bool MayBeIgnored { get; private set; }

    [ObservableProperty]
    public partial string ActLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanStop { get; private set; }

    [ObservableProperty]
    public partial bool MayBeSummarisedAgain { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<FiledPlace> Filed { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsFiledUnderNothing { get; private set; }

    [ObservableProperty]
    public partial bool MayBeFiled { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Voices { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CorrectionRow> Corrections { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    [ObservableProperty]
    public partial string? ArchiveLabel { get; private set; }

    [ObservableProperty]
    public partial bool MayDeleteAudio { get; private set; }

    [ObservableProperty]
    public partial bool MayDeleteTranscript { get; private set; }

    [ObservableProperty]
    public partial bool MayDeleteMeeting { get; private set; }

    public void OnNavigatedTo(object? parameter)
    {
        if (parameter is Guid meeting && meeting != _meeting)
        {
            Show(meeting);
        }
        else
        {
            Refresh();
        }
    }

    public void OnNavigatedFrom(bool goingBack)
    {
        if (goingBack)
        {
            Close();
        }
        else
        {
            _workWatch.Stop();
            Player.Pause();
        }
    }

    public bool CanNavigateFrom() => CommitTheName();

    private void Show(Guid meeting)
    {
        Player.Stop();
        _meeting = meeting;
        _name = string.Empty;
        IsRenaming = false;
        Draw(theRecordingToo: true);
    }

    private void Refresh() => Draw(theRecordingToo: false);

    private void Close()
    {
        Player.Stop();
        _workWatch.Stop();
        _meeting = null;
        _name = string.Empty;
        IsRenaming = false;
        Draw(theRecordingToo: false);
    }

    public void StartRenaming()
    {
        if (_detail is null)
        {
            return;
        }

        TypedName = _name;
        IsRenaming = true;
    }

    public void CancelRenaming()
    {
        TypedName = _name;
        IsRenaming = false;
    }

    public void FinishRenaming()
    {
        if (IsRenaming && CommitTheName())
        {
            IsRenaming = false;
        }
    }

    [RelayCommand]
    private void Classify() => Away<MeetingClassificationViewModel>();

    [RelayCommand]
    private void NameTheVoices() => Away<SpeakerNamesViewModel>();

    [RelayCommand]
    private void Correct(string? asWritten)
    {
        if (_meeting is { } meeting)
        {
            _navigation.NavigateTo<CorrectionsViewModel>(new CorrectionTarget(meeting, asWritten));
        }
    }

    [RelayCommand]
    private void Ignore() => Write((root, meeting) => _meetings.Decline(root, meeting));

    // Queues the next stage; a transcription sends the audio to Deepgram and spends credits, and this
    // press is the approval.
    [RelayCommand]
    private void Take() => Write((root, meeting) => _meetings.Take(root, meeting));

    [RelayCommand]
    private void StopSummary() => Write((root, meeting) => _meetings.StopSummary(root, meeting));

    [RelayCommand]
    private void SummariseAgain() => Write((root, meeting) => _meetings.SummariseAgain(root, meeting));

    [RelayCommand]
    private void Archive()
    {
        if (_detail is not { } detail)
        {
            return;
        }

        var archiving = detail.Read.Meeting.ArchivedAt is null;

        if (Write((root, meeting) => _meetings.Archive(root, meeting, archiving), redraw: !archiving) && archiving)
        {
            Leave();
        }
    }

    [RelayCommand]
    private Task DeleteAudio() => _guard.RunAsync(() => DeleteAsync(MeetingPart.Audio, "Meeting_DeleteTheAudio".GetLocalized(), "Meeting_DeletingTheAudioLoses".GetLocalized()));

    [RelayCommand]
    private Task DeleteTranscript() => _guard.RunAsync(() => DeleteAsync(MeetingPart.Transcript, "Meeting_DeleteTheTranscript".GetLocalized(), "Meeting_DeletingTheTranscriptLoses".GetLocalized()));

    [RelayCommand]
    private Task DeleteMeeting() => _guard.RunAsync(() => DeleteAsync(MeetingPart.Whole, "Meeting_DeleteTheMeeting".GetLocalized(), "Meeting_DeletingTheMeetingLoses".GetLocalized()));

    // Deleting asks first and cannot be undone; a transcript was paid for and the audio is not recorded twice.
    private async Task DeleteAsync(MeetingPart part, string title, string loses)
    {
        if (_meeting is not { } meeting || _session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var keepsTheAudio = part is MeetingPart.Transcript;

        if (!keepsTheAudio)
        {
            Player.Stop();
        }

        var gone = false;

        try
        {
            if (!await _dialogs.ConfirmAsync(
                title, loses, "Meeting_Delete".GetLocalized(), "Common_Cancel".GetLocalized()))
            {
                Draw(theRecordingToo: !keepsTheAudio);
                return;
            }

            var refused = await Task.Run(() => _meetings.Remove(folder, meeting, part));
            gone = refused is null && part is MeetingPart.Whole;

            switch (refused)
            {
                case RemovalRefusal.WorkIsUnderWay:
                    _notifications.Error("Meeting_NotWhileWorkIsUnderWay".GetLocalized());
                    break;
                case RemovalRefusal.ARecordingOfItIsWaiting:
                    _notifications.Error("Meeting_NotWhileItsRecordingWaits".GetLocalized());
                    break;
                case not null:
                    _notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
                    break;
            }
        }
        catch (MeetingStageException)
        {
            _notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException || ScreenFailures.Reportable(failed))
        {
            _notifications.Error("Meeting_ItCouldNotBeDeleted".GetLocalized());
        }

        if (_meeting != meeting)
        {
            return;
        }

        if (gone)
        {
            Leave();
            return;
        }

        Draw(theRecordingToo: !keepsTheAudio);
    }

    private void Leave()
    {
        Close();
        _navigation.GoBack();
    }

    private void Away<TViewModel>()
    {
        if (_meeting is { } meeting)
        {
            _navigation.NavigateTo<TViewModel>(meeting);
        }
    }

    private bool Write(Action<DirectoryInfo, Guid> write, bool redraw = true)
    {
        if (_meeting is not { } meeting || _session.Corpus?.Folder is not { } folder)
        {
            return false;
        }

        var done = false;

        try
        {
            write(folder, meeting);
            done = true;
        }
        catch (MeetingStageException)
        {
            _notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        if (redraw || !done)
        {
            Draw(theRecordingToo: false);
        }

        return done;
    }

    private bool CommitTheName()
    {
        if (_detail is null || !IsRenaming || string.Equals(TypedName, _name, StringComparison.Ordinal))
        {
            return true;
        }

        if (_meeting is not { } meeting || _session.Corpus?.Folder is not { } folder)
        {
            return true;
        }

        try
        {
            _meetings.Name(folder, meeting, TypedName);
            _name = TypedName;
            ShowTheName();
            return true;
        }
        catch (MeetingStageException)
        {
            _notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        return false;
    }

    private async Task AskTheWorkAsync()
    {
        if (_askingTheWork || _meeting is not { } meeting || _session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        _askingTheWork = true;

        try
        {
            var owed = await Task.Run(() => _meetings.Work(folder, meeting));

            if (_workWatch.IsRunning && _meeting == meeting && _detail is { } detail
                && (owed.Stage, owed.Status) != (detail.Read.Progress.Stage, detail.Read.Progress.Status) && CommitTheName())
            {
                Refresh();
            }
        }
        catch (MeetingStageException)
        {
            _workWatch.Stop();
            _notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            _workWatch.Stop();
            _notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message));
        }
        finally
        {
            _askingTheWork = false;
        }
    }

    private void Draw(bool theRecordingToo)
    {
        _detail = null;
        _unreadable = null;

        if (_meeting is { } meeting)
        {
            if (_session.Corpus?.Folder is not { } folder)
            {
                _unreadable = "Common_TheCorpusCouldNotBeOpened".GetLocalized(_session.Corpus?.Path);
            }
            else
            {
                try
                {
                    _detail = _meetings.Read(folder, meeting);
                }
                catch (MeetingStageException)
                {
                    _unreadable = "Common_ThatIsNoLongerHowItWas".GetLocalized();
                }
                catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
                {
                    _unreadable = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
                }
            }
        }

        Render(theRecordingToo);
        OnPropertyChanged(nameof(DataLine));
    }

    private void Render(bool theRecordingToo)
    {
        if (_detail is not { } detail)
        {
            _workWatch.Stop();
            _name = string.Empty;
            TypedName = string.Empty;
            IsRenaming = false;
            Title = string.Empty;
            IsNamed = true;
            MayBeRenamed = false;
            IsTranscribed = IsSummarised = false;
            SummaryFailed = string.Empty;
            Summaries = [];
            Abstract = Body = string.Empty;
            HasAbstract = false;
            Sections = [];
            Transcript = [];
            IsWorkUnderWay = IsWorkRunning = IsWorkWaiting = false;
            MayBeIgnored = CanStop = MayBeSummarisedAgain = false;
            ActLabel = string.Empty;
            Filed = [];
            IsFiledUnderNothing = false;
            MayBeFiled = false;
            Voices = [];
            Corrections = [];
            IsLoaded = false;

            if (theRecordingToo)
            {
                Player.Stop();
            }

            return;
        }

        var read = detail.Read;
        var owed = read.Progress;
        var left = read.Insights.Rewritten(text => SpeakerLabels.Replace(
            text, label => detail.Voices.ForLabel(label) is { } voice ? VoiceFormatter.ReadsAs(voice) : label));
        var written = owed.Stage is not MeetingStage.Recording;
        var underWay = owed.Standing is StageStanding.Running or StageStanding.Underway;

        _name = read.Meeting.Title ?? string.Empty;

        if (!IsRenaming)
        {
            TypedName = _name;
        }

        ShowTheName();
        MayBeRenamed = written;

        if (underWay)
        {
            _workWatch.Start();
        }
        else
        {
            _workWatch.Stop();
        }

        IsTranscribed = owed.Stage is MeetingStage.Transcribed or MeetingStage.Summarised;
        IsSummarised = owed.Stage is MeetingStage.Summarised;
        TranscribedBy = left.Wrote is { Transcriber: { } who, TranscribedAt: { } when }
            ? DisplayFormatter.Beside(who, DisplayFormatter.At(when))
            : "Meeting_NotRecorded".GetLocalized();
        SummarisedBy = left.Wrote is { Summariser: { } model, SummarisedAt: { } then }
            ? DisplayFormatter.Beside(model, DisplayFormatter.At(then))
            : "Meeting_NotRecorded".GetLocalized();

        var lastFailed = IsSummarised ? owed.Failed : null;
        SummaryFailed = (IsSummarised, read.SummaryRefusal, lastFailed) switch
        {
            (false, { } refusal, _) => Refused(refusal, "Meeting_SummaryNotAcceptedOn".GetLocalized(), "Meeting_SummaryNotAccepted".GetLocalized()),
            (_, { } refusal, JobFailure.ExtractionRefused) => Refused(refusal, "Meeting_TheLastSummaryWasNotAcceptedOn".GetLocalized(), "Meeting_TheLastSummaryWasNotAccepted".GetLocalized()),
            (_, _, { } failure) => MeetingStatusFormatter.Failed(failure),
            _ => string.Empty,
        };

        // Newest first, so the first is the latest.
        Summaries = read.Summaries.Count > 1
            ? [.. read.Summaries.Select((given, at) =>
                DisplayFormatter.Beside(DisplayFormatter.At(given.AcceptedAt), given.WrittenBy)
                + (at == 0 ? " " + "Meeting_LatestSummary".GetLocalized() : string.Empty))]
            : [];
        ShownSummary = read.Summaries.ToList().FindIndex(given => given.IsShown);

        Abstract = left.Abstract ?? string.Empty;
        Body = left.Body ?? string.Empty;
        HasAbstract = Abstract.Length > 0 || Body.Length > 0;
        Sections = [.. Enum.GetValues<InsightKind>()
            .Select(kind => (Kind: kind, Things: left.Of(kind)))
            .Where(section => section.Things.Count > 0)
            .Select(section => new LeftSection(
                SectionTitle(section.Kind),
                section.Things.Count.ToString(CultureInfo.CurrentCulture),
                [.. section.Things.Select(thing => new LeftItem(
                    thing.Says, DisplayFormatter.Long(thing.At), Around(detail, thing.TurnOrdinal), () => Player.GoTo(thing.At)))]))];

        Transcript = [.. detail.Turns.Select(marked => new TranscriptLine(
            VoiceOf(detail, marked.Turn.SpeakerLabel),
            DisplayFormatter.Long(marked.Turn.Start),
            marked.Turn.Text,
            marked.Marks,
            new RelayCommand(() => Player.GoTo(marked.Turn.Start)),
            CorrectCommand))];

        IsWorkUnderWay = underWay;
        IsWorkRunning = owed.Standing is StageStanding.Running;
        IsWorkWaiting = underWay && !IsWorkRunning;
        WorkStatus = MeetingStatusFormatter.Status(owed.Status);
        MayBeIgnored = !underWay && owed.CanDecline && owed.Next is not null;
        ActLabel = !underWay && owed.CanStart && owed.Next is { } next ? MeetingStatusFormatter.Action(next) : string.Empty;
        CanStop = owed.CanStop;
        MayBeSummarisedAgain = owed.CanRerun;

        MayBeFiled = written;
        Filed = [.. detail.Filing
            .GroupBy(found => found.Path.Nodes[^1].Id)
            .Select(group => group.First().Path)
            .Select(path => new FiledPlace(
                DisplayFormatter.Inside([.. path.Nodes.Select(node => node.Name)]),
                new RelayCommand(() => _navigation.NavigateTo<NodeDetailViewModel>(path.Nodes[^1].Id))))];
        IsFiledUnderNothing = Filed.Count == 0;

        // Voices put on the same person are one row: Deepgram may split one speaker into several.
        Voices = [.. detail.Voices.Voices
            .GroupBy(voice => (object?)voice.PersonId ?? voice.Label)
            .Select(person => DisplayFormatter.Beside(
                VoiceFormatter.ReadsAs(person.First()), VoiceFormatter.TurnsSaid(person.Sum(voice => voice.TurnsSaid))))];

        Corrections = [.. CorrectionMarks.Seen(detail.Turns)
            .Select(seen => new CorrectionRow(seen.Before, seen.After, seen.Times > 1 ? "×" + seen.Times : null))];

        IsLoaded = true;
        ArchiveLabel = read.Meeting.ArchivedAt is null ? "Meeting_Archive".GetLocalized() : "Meeting_Unarchive".GetLocalized();
        MayDeleteAudio = detail.Removable.Contains(MeetingPart.Audio);
        MayDeleteTranscript = detail.Removable.Contains(MeetingPart.Transcript);
        MayDeleteMeeting = detail.Removable.Contains(MeetingPart.Whole);

        if (theRecordingToo)
        {
            Player.Open(read.Audio, read.AudioState, left.Markers);
        }
        else
        {
            Player.Mark(left.Markers);
        }
    }

    private void ShowTheName()
    {
        IsNamed = _name.Length > 0;
        Title = IsNamed ? _name : "Common_AMeetingNobodyHasNamed".GetLocalized();
    }

    // The ComboBox sets -1 while its items are replaced; only a real pick of another summary is written.
    partial void OnShownSummaryChanged(int value)
    {
        if (_detail?.Read.Summaries.ElementAtOrDefault(value) is { IsShown: false } given)
        {
            Write((root, meeting) => _meetings.ShowSummary(root, meeting, given.RunId));
        }
    }

    private IReadOnlyList<SpokenLine> Around(MeetingDetail detail, int ordinal) =>
    [
        .. detail.Turns
            .Select(marked => marked.Turn)
            .Where(turn => Math.Abs(turn.Ordinal - ordinal) <= MeetingRepository.TurnsEitherSide)
            .Select(turn => new SpokenLine(
                DisplayFormatter.Beside(VoiceOf(detail, turn.SpeakerLabel), DisplayFormatter.Long(turn.Start)), turn.Text)),
    ];

    private string VoiceOf(MeetingDetail detail, string label) =>
        VoiceFormatter.ReadsAs(detail.Voices.ForLabel(label)!);

    private string Refused(ExtractionRefusal refusal, string on, string plain)
    {
        var condition = refusal.Condition switch
        {
            ExtractionCondition.NotTheSchema => "Meeting_RefusedNotTheSchema".GetLocalized(),
            ExtractionCondition.InputNotAsPrepared => "Meeting_RefusedInputNotAsPrepared".GetLocalized(),
            ExtractionCondition.AnotherMeeting => "Meeting_RefusedAnotherMeeting".GetLocalized(),
            ExtractionCondition.SpeakerNotInTheMeeting => "Meeting_RefusedSpeakerNotInTheMeeting".GetLocalized(),
            ExtractionCondition.NoEvidence => "Meeting_RefusedNoEvidence".GetLocalized(),
            ExtractionCondition.NoSuchTurn => "Meeting_RefusedNoSuchTurn".GetLocalized(),
            ExtractionCondition.NotTheTurnCited => "Meeting_RefusedNotTheTurnCited".GetLocalized(),
            ExtractionCondition.QuoteNotInTheTurn => "Meeting_RefusedQuoteNotInTheTurn".GetLocalized(),
            _ => "Meeting_RefusedCitedAgainElsewhere".GetLocalized(),
        };

        return refusal.Statement is { } statement ? string.Format(CultureInfo.CurrentCulture, on, condition, statement) : string.Format(CultureInfo.CurrentCulture, plain, condition);
    }

    private static string SectionTitle(InsightKind kind) => kind switch
    {
        InsightKind.Decision => "Meeting_WhatWasDecided".GetLocalized(),
        InsightKind.Action => "Meeting_WhatIsLeftToDo".GetLocalized(),
        _ => "Meeting_WhatWasLeftUnresolved".GetLocalized(),
    };
}
