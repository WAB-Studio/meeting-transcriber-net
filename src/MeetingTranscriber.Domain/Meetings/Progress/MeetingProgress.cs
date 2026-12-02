using System.Linq.Expressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Domain.Meetings.Progress;

public sealed record MeetingProgress(Guid MeetingId, MeetingStage Stage, StageStanding Standing)
{
    public JobFailure? Failed { get; init; }

    public JobKind? Next => Stage.Offers();

    public MeetingStatus Status => (Stage, Standing) switch
    {
        (_, StageStanding.AwaitingUser) => MeetingStatus.Stopped,
        (MeetingStage.Recording, _) => MeetingStatus.NoAudio,
        (_, StageStanding.Running) => (Next ?? Stage.OffersAgain()) is JobKind.Transcribe
            ? MeetingStatus.Transcribing
            : MeetingStatus.Summarising,
        (_, StageStanding.Underway) => MeetingStatus.Queued,
        (_, StageStanding.Declined) => MeetingStatus.Ignored,
        (MeetingStage.Recorded, _) => MeetingStatus.Recorded,
        (MeetingStage.Transcribed, _) => MeetingStatus.Transcribed,
        _ => MeetingStatus.Summarised,
    };

    public bool CanStart => Standing.CanStart();

    public bool CanDecline => Next is not null && Standing.CanDecline();

    public bool CanRerun => Stage.OffersAgain() is not null && Standing is StageStanding.NothingToDo;

    public bool CanStop =>
        (Next is JobKind.Extract && Standing is StageStanding.Running)
        || (Next is null
            && Stage.OffersAgain() is JobKind.Extract
            && Standing is StageStanding.Running or StageStanding.Underway);

    public static Expression<Func<ProcessingJob, bool>> IsJobAwaitingUser { get; } =
        job => job.State == JobState.AwaitingUser;

    public bool IsAwaitingUser => Standing is StageStanding.AwaitingUser;

    public static MeetingProgress Of(Guid meetingId, IEnumerable<ArtifactKind> artifacts, IEnumerable<ProcessingJob> jobs)
    {
        var mine = jobs.ToArray();

        var stage = MeetingStageExtensions.Of(
            artifacts,
            mine.Where(job => job.State is JobState.Succeeded).Select(job => job.Kind));

        var next = stage.Offers();
        var again = stage.OffersAgain();
        var ofNext = (next ?? again) is { } kind ? mine.Where(job => job.Kind == kind).ToArray() : [];
        var standingOfNext = MeetingStageExtensions.StandingOf(ofNext.Select(job => job.State));

        // A job waiting on a person (a cost to approve, a restart mid-call) stops the whole meeting.
        var standing = mine.Any(job => job.State == JobState.AwaitingUser)
            ? StageStanding.AwaitingUser
            : next is not null
                ? standingOfNext
                : again is not null && standingOfNext is StageStanding.Running or StageStanding.Underway
                    ? standingOfNext
                    : StageStanding.NothingToDo;

        var newest = ofNext.OrderByDescending(job => job.CreatedAt).FirstOrDefault();

        return new MeetingProgress(meetingId, stage, standing)
        {
            Failed = newest is { State: JobState.FailedPermanent } failed ? failed.Failure : null,
        };
    }
}
