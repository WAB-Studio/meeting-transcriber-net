using System.Collections.Frozen;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Domain.Meetings.Progress;

public static class MeetingStageExtensions
{
    public static IReadOnlySet<ArtifactKind> Milestones { get; } =
        new[] { ArtifactKind.Audio, ArtifactKind.DeepgramResponse, ArtifactKind.Extraction }.ToFrozenSet();

    public static JobKind? Offers(this MeetingStage stage) => stage switch
    {
        MeetingStage.Recorded => JobKind.Transcribe,
        MeetingStage.Transcribed => JobKind.Extract,
        _ => null,
    };

    // Only a summary is offered again; a transcription is paid and never re-offered on its own.
    public static JobKind? OffersAgain(this MeetingStage stage) =>
        stage is MeetingStage.Summarised ? JobKind.Extract : null;

    // A stage is reached by its artifact on disk or by the job that produced it having succeeded.
    public static MeetingStage Of(IEnumerable<ArtifactKind> artifacts, IEnumerable<JobKind> succeeded)
    {
        var has = artifacts.ToHashSet();
        var landed = succeeded.ToHashSet();

        if (has.Contains(ArtifactKind.Extraction) || landed.Contains(JobKind.Extract))
        {
            return MeetingStage.Summarised;
        }

        if (has.Contains(ArtifactKind.DeepgramResponse) || landed.Contains(JobKind.Transcribe))
        {
            return MeetingStage.Transcribed;
        }

        return has.Contains(ArtifactKind.Audio) ? MeetingStage.Recorded : MeetingStage.Recording;
    }

    public static StageStanding StandingOf(IEnumerable<JobState> states)
    {
        var seen = states.ToHashSet();

        if (seen.Contains(JobState.Running))
        {
            return StageStanding.Running;
        }

        if (seen.Any(state => state.IsQueued()))
        {
            return StageStanding.Underway;
        }

        return seen.Contains(JobState.Cancelled) ? StageStanding.Declined : StageStanding.Offered;
    }

    public static bool CanStart(this StageStanding standing) =>
        standing is StageStanding.Offered or StageStanding.Declined;

    public static bool CanDecline(this StageStanding standing) =>
        standing is StageStanding.Offered or StageStanding.Declined or StageStanding.Underway;
}
