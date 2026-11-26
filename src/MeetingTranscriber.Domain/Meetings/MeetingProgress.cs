using System.Linq.Expressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Domain.Meetings;

public sealed record MeetingProgress(Guid MeetingId, MeetingStage Stage, StageStanding Standing)
{
    public JobFailure? Failed { get; init; }

    public JobKind? Next => Stage.Offers();

    public MeetingStatus Status => (Stage, Standing) switch
    {
        (_, StageStanding.AwaitingUser) => MeetingStatus.Stopped,
        (MeetingStage.Recording, _) => MeetingStatus.NoAudio,
        (_, StageStanding.Running) => (Next ?? Stage.OffersAgain()) switch
        {
            JobKind.Transcribe => MeetingStatus.Transcribing,
            JobKind.Extract => MeetingStatus.Summarising,
            _ => throw new InvalidOperationException($"Nothing runs at stage '{Stage}'."),
        },
        (_, StageStanding.Underway) => MeetingStatus.Queued,
        (_, StageStanding.Declined) => MeetingStatus.Ignored,
        (MeetingStage.Recorded, StageStanding.Offered) => MeetingStatus.Recorded,
        (MeetingStage.Transcribed, StageStanding.Offered) => MeetingStatus.Transcribed,
        (MeetingStage.Summarised, StageStanding.NothingToDo) => MeetingStatus.Summarised,
        _ => throw new InvalidOperationException(
            $"A meeting at stage '{Stage}' standing '{Standing}' has no status."),
    };

    public bool CanStart => Standing.CanStart();

    public bool CanDecline => Next is not null && Standing.CanDecline();

    public bool CanRerun => Stage.OffersAgain() is not null && Standing is StageStanding.NothingToDo;

    public bool CanStop =>
        (Next is JobKind.Extract && Standing is StageStanding.Running)
        || (Next is null
            && Stage.OffersAgain() is JobKind.Extract
            && Standing is StageStanding.Running or StageStanding.Underway);

    public static Expression<Func<ProcessingJob, bool>> IsJobAwaitingUser { get; } = Rule();

    private static readonly Func<ProcessingJob, bool> Stopped = Rule().Compile();

    private static Expression<Func<ProcessingJob, bool>> Rule() =>
        job => job.State == JobState.AwaitingUser;

    public bool IsAwaitingUser => Standing is StageStanding.AwaitingUser;

    private static StageStanding AgainStandingOf(IEnumerable<JobState> states)
    {
        var standing = MeetingStageExtensions.StandingOf(states);

        return standing is StageStanding.Running or StageStanding.Underway ? standing : StageStanding.NothingToDo;
    }

    public static MeetingProgress Of(Guid meetingId, IEnumerable<ArtifactKind> artifacts, IEnumerable<ProcessingJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(jobs);

        var mine = jobs.ToArray();

        if (Array.Find(mine, job => job.MeetingId != meetingId) is { } stray)
        {
            throw new ArgumentException(
                $"A {stray.Kind} job of meeting {stray.MeetingId} was passed as meeting {meetingId}'s.",
                nameof(jobs));
        }

        var stage = MeetingStageExtensions.Of(
            artifacts,
            mine.Where(job => job.State is JobState.Succeeded).Select(job => job.Kind));

        var next = stage.Offers();
        var again = stage.OffersAgain();
        var ofNext = (next ?? again) is { } kind ? mine.Where(job => job.Kind == kind).ToArray() : [];

        var standing = mine.Any(Stopped)
            ? StageStanding.AwaitingUser
            : next is not null
                ? MeetingStageExtensions.StandingOf(ofNext.Select(job => job.State))
                : again is not null
                    ? AgainStandingOf(ofNext.Select(job => job.State))
                    : StageStanding.NothingToDo;

        var newest = ofNext.OrderByDescending(job => job.CreatedAt).FirstOrDefault();

        return new MeetingProgress(meetingId, stage, standing)
        {
            Failed = newest is { State: JobState.FailedPermanent } failed ? failed.Failure : null,
        };
    }
}
