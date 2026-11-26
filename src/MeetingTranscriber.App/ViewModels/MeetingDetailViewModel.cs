using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.UI.Dispatching;


namespace MeetingTranscriber.App.ViewModels;

public sealed record SpokenLine(string Heading, string Text);

public sealed record LeftSection(string Title, string Count, IReadOnlyList<LeftItem> Things);

public sealed partial class LeftItem : ObservableObject
{
    public LeftItem(string says, string at, IReadOnlyList<SpokenLine> around, Action goTo)
    {
        Says = says;
        At = at;
        Around = around;
        Open = new RelayCommand(() =>
        {
            goTo();
            IsUnfolded = !IsUnfolded;
        });
    }

    public string Says { get; }

    public string At { get; }

    public IReadOnlyList<SpokenLine> Around { get; }

    public IRelayCommand Open { get; }

    [ObservableProperty]
    public partial bool IsUnfolded { get; private set; }
}

public sealed record TranscriptLine(
    string Who, string At, string Text, IReadOnlyList<CorrectionMark> Marks, IRelayCommand GoTo, IRelayCommand<string?> Correct);

public sealed record SummaryChoice(string Label, bool IsShown, IRelayCommand Choose);

public sealed record FiledPlace(string Name, IRelayCommand Open);

public sealed record CorrectionRow(string Before, string After, string? Times);

public sealed partial class MeetingDetailViewModel : ObservableObject, INavigationAware
{
    private readonly AppSession _session;
    private readonly MeetingDetailService _meetings;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly DispatcherQueueTimer _workWatch;
    private Guid? _meeting;
    private MeetingDetail? _detail;
    private string _name = string.Empty;
    private bool _askingTheWork;

    public MeetingDetailViewModel(AppSession session, MeetingDetailService meetings, INavigationService navigation, IDialogService dialogs, PlayerViewModel player)
    {
        _session = session;
        _meetings = meetings;
        _navigation = navigation;
        _dialogs = dialogs;
        Player = player;
        _workWatch = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _workWatch.Interval = TimeSpan.FromSeconds(2);
        _workWatch.Tick += (_, _) => _ = AskTheWorkAsync();
    }

    public PlayerViewModel Player { get; }

    public bool IsOpen => _meeting is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DataLine))]
    public partial string? Status { get; private set; }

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
            var status = Status ?? (_detail is { } read ? _session.Text(MeetingStatusFormatter.Status(read.Read.Owed.Status)) : string.Empty);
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
    public partial string? SummaryFailed { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<SummaryChoice> Summaries { get; private set; } = [];

    [ObservableProperty]
    public partial string? Abstract { get; private set; }

    [ObservableProperty]
    public partial string? Body { get; private set; }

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
    public partial string? ActLabel { get; private set; }

    [ObservableProperty]
    public partial bool MayBeStopped { get; private set; }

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

    public void Refresh() => Draw(theRecordingToo: false);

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

    [RelayCommand]
    private void Take() => Write((root, meeting) => _meetings.Take(root, meeting));

    [RelayCommand]
    private void StopTheSummary() => Write((root, meeting) => _meetings.StopTheSummary(root, meeting));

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
    private Task DeleteAudio() => DeleteAsync(MeetingPart.Audio, UiTexts.DeleteTheAudio, UiTexts.DeletingTheAudioLoses);

    [RelayCommand]
    private Task DeleteTranscript() => DeleteAsync(MeetingPart.Transcript, UiTexts.DeleteTheTranscript, UiTexts.DeletingTheTranscriptLoses);

    [RelayCommand]
    private Task DeleteMeeting() => DeleteAsync(MeetingPart.Whole, UiTexts.DeleteTheMeeting, UiTexts.DeletingTheMeetingLoses);

    private async Task DeleteAsync(MeetingPart part, UiText title, UiText loses)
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
                _session.Text(title), _session.Text(loses), _session.Text(UiTexts.Delete), _session.Text(UiTexts.Cancel)))
            {
                Draw(theRecordingToo: !keepsTheAudio);
                return;
            }

            var refused = await Task.Run(() => _meetings.Remove(folder, meeting, part));
            gone = refused is null && part is MeetingPart.Whole;

            if (refused is { } because)
            {
                Status = _session.Text(because switch
                {
                    RemovalRefusal.WorkIsUnderWay => UiTexts.NotWhileWorkIsUnderWay,
                    RemovalRefusal.ARecordingOfItIsWaiting => UiTexts.NotWhileItsRecordingWaits,
                    _ => UiTexts.ThatIsNoLongerHowItWas,
                });
            }
        }
        catch (MeetingStageException stale)
        {
            Status = _session.Text(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException || ScreenFailures.Reportable(failed))
        {
            Status = _session.Text(UiTexts.ItCouldNotBeDeleted);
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

        Draw(theRecordingToo: !keepsTheAudio, keepTheStatus: true);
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
        catch (MeetingStageException stale)
        {
            Status = _session.Text(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = _session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        if (redraw || !done)
        {
            Draw(theRecordingToo: false, keepTheStatus: true);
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
        catch (MeetingStageException gone)
        {
            Status = _session.Text(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = _session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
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
                && (owed.Stage, owed.Status) != (detail.Read.Owed.Stage, detail.Read.Owed.Status) && CommitTheName())
            {
                Refresh();
            }
        }
        catch (MeetingStageException gone)
        {
            _workWatch.Stop();
            Status = _session.Text(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            _workWatch.Stop();
            Status = _session.Text(UiTexts.ThatDidNotGoThrough, unreadable.Message);
        }
        finally
        {
            _askingTheWork = false;
        }
    }

    private void Draw(bool theRecordingToo, bool keepTheStatus = false)
    {
        var said = keepTheStatus ? Status : null;
        _detail = null;
        Status = null;

        if (_meeting is { } meeting)
        {
            if (_session.Corpus?.Folder is not { } folder)
            {
                Status = _session.Text(UiTexts.TheCorpusCouldNotBeOpened, _session.Corpus?.Path);
            }
            else
            {
                try
                {
                    _detail = _meetings.Read(folder, meeting);
                }
                catch (MeetingStageException gone)
                {
                    Status = _session.Text(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
                }
                catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
                {
                    Status = _session.Text(UiTexts.ThatDidNotGoThrough, unreadable.Message);
                }
            }
        }

        Status = said ?? Status;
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
            SummaryFailed = null;
            Summaries = [];
            Abstract = Body = null;
            HasAbstract = false;
            Sections = [];
            Transcript = [];
            IsWorkUnderWay = IsWorkRunning = IsWorkWaiting = false;
            MayBeIgnored = MayBeStopped = MayBeSummarisedAgain = false;
            ActLabel = null;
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
        var owed = read.Owed;
        var left = read.Left;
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
            : _session.Text(UiTexts.NotRecorded);
        SummarisedBy = left.Wrote is { Summariser: { } model, SummarisedAt: { } then }
            ? DisplayFormatter.Beside(model, DisplayFormatter.At(then))
            : _session.Text(UiTexts.NotRecorded);

        var lastFailed = IsSummarised ? owed.Failed : null;
        SummaryFailed = (IsSummarised, read.WhyTheSummaryWasRefused, lastFailed) switch
        {
            (false, { } refusal, _) => Refused(refusal, UiTexts.SummaryNotAcceptedOn, UiTexts.SummaryNotAccepted),
            (_, { } refusal, JobFailure.ExtractionRefused) => Refused(refusal, UiTexts.TheLastSummaryWasNotAcceptedOn, UiTexts.TheLastSummaryWasNotAccepted),
            (_, _, { } failure) => _session.Text(MeetingStatusFormatter.Failed(failure)),
            _ => null,
        };

        Summaries = read.EverySummary.Count > 1
            ? [.. read.EverySummary.Select(given => new SummaryChoice(
                DisplayFormatter.Beside(given.WrittenBy, DisplayFormatter.At(given.AcceptedAt)),
                given.IsShown,
                new RelayCommand(() => ShowSummary(given))))]
            : [];

        Abstract = left.Abstract;
        Body = left.Body;
        HasAbstract = Abstract is not null || Body is not null;
        Sections = [.. Enum.GetValues<LeftKind>()
            .Select(kind => (Kind: kind, Things: left.Of(kind)))
            .Where(section => section.Things.Count > 0)
            .Select(section => new LeftSection(
                _session.Text(SectionTitle(section.Kind)),
                section.Things.Count.ToString(UiLanguages.Culture(_session.Language)),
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
        WorkStatus = _session.Text(MeetingStatusFormatter.Status(owed.Status));
        MayBeIgnored = !underWay && owed.MayBeLeft && owed.Next is not null;
        ActLabel = !underWay && owed.MayBeTaken && owed.Next is { } next ? _session.Text(MeetingStatusFormatter.Action(next)) : null;
        MayBeStopped = owed.MayBeStopped;
        MayBeSummarisedAgain = owed.MayBeAskedAgain;

        MayBeFiled = written;
        Filed = [.. detail.Filing
            .GroupBy(found => found.Path.Nodes[^1].Id)
            .Select(group => group.First().Path)
            .Select(path => new FiledPlace(
                DisplayFormatter.Inside([.. path.Nodes.Select(node => node.Name)]),
                new RelayCommand(() => _navigation.NavigateTo<NodeDetailViewModel>(path.Nodes[^1].Id))))];
        IsFiledUnderNothing = Filed.Count == 0;

        Voices = [.. detail.Voices.Voices.Select(voice => DisplayFormatter.Beside(
            VoiceFormatter.ReadsAs(voice, _session.Language), VoiceFormatter.TurnsSaid(voice.TurnsSaid, _session.Language)))];

        Corrections = [.. CorrectionMarks.Seen(detail.Turns)
            .Select(seen => new CorrectionRow(seen.Before, seen.After, seen.Times > 1 ? "×" + seen.Times : null))];

        IsLoaded = true;
        ArchiveLabel = _session.Text(read.Meeting.ArchivedAt is null ? UiTexts.Archive : UiTexts.Unarchive);
        MayDeleteAudio = detail.Removable.Contains(MeetingPart.Audio);
        MayDeleteTranscript = detail.Removable.Contains(MeetingPart.Transcript);
        MayDeleteMeeting = detail.Removable.Contains(MeetingPart.Whole);

        if (theRecordingToo)
        {
            Player.Open(read.Audio, read.TheRecording, left.MarkedAlongTheMeeting);
        }
        else
        {
            Player.Mark(left.MarkedAlongTheMeeting);
        }
    }

    private void ShowTheName()
    {
        IsNamed = _name.Length > 0;
        Title = IsNamed ? _name : _session.Text(UiTexts.AMeetingNobodyHasNamed);
    }

    private void ShowSummary(GivenSummary given)
    {
        if (!given.IsShown)
        {
            Write((root, meeting) => _meetings.ShowSummary(root, meeting, given.RunId));
        }
    }

    private IReadOnlyList<SpokenLine> Around(MeetingDetail detail, int ordinal) =>
    [
        .. detail.Turns
            .Select(marked => marked.Turn)
            .Where(turn => Math.Abs(turn.Ordinal - ordinal) <= MeetingReading.TurnsEitherSide)
            .Select(turn => new SpokenLine(
                DisplayFormatter.Beside(VoiceOf(detail, turn.SpeakerLabel), DisplayFormatter.Long(turn.Start)), turn.Text)),
    ];

    private string VoiceOf(MeetingDetail detail, string label) =>
        VoiceFormatter.ReadsAs(detail.Voices.ForLabel(label)!, _session.Language);

    private string Refused(ExtractionRefusal refusal, UiText on, UiText plain)
    {
        var condition = _session.Text(refusal.Condition switch
        {
            ExtractionCondition.NotTheSchema => UiTexts.RefusedNotTheSchema,
            ExtractionCondition.InputNotAsPrepared => UiTexts.RefusedInputNotAsPrepared,
            ExtractionCondition.AnotherMeeting => UiTexts.RefusedAnotherMeeting,
            ExtractionCondition.SpeakerNotInTheMeeting => UiTexts.RefusedSpeakerNotInTheMeeting,
            ExtractionCondition.NoEvidence => UiTexts.RefusedNoEvidence,
            ExtractionCondition.NoSuchTurn => UiTexts.RefusedNoSuchTurn,
            ExtractionCondition.NotTheTurnCited => UiTexts.RefusedNotTheTurnCited,
            ExtractionCondition.QuoteNotInTheTurn => UiTexts.RefusedQuoteNotInTheTurn,
            _ => UiTexts.RefusedCitedAgainElsewhere,
        });

        return refusal.Statement is { } statement ? _session.Text(on, condition, statement) : _session.Text(plain, condition);
    }

    private static UiText SectionTitle(LeftKind kind) => kind switch
    {
        LeftKind.Decision => UiTexts.WhatWasDecided,
        LeftKind.Action => UiTexts.WhatIsLeftToDo,
        _ => UiTexts.WhatWasLeftUnresolved,
    };
}
