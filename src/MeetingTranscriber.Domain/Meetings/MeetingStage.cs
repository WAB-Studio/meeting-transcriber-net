using System.Collections.Frozen;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Domain.Meetings;

public enum MeetingStage
{
    Recording = 1,

    Recorded = 2,

    Transcribed = 3,

    Summarised = 4,
}

public enum StageStanding
{
    Offered = 1,

    Underway = 2,

    StoppedOnAPerson = 3,

    Declined = 4,

    NothingToDo = 5,

    Running = 6,
}

public static class MeetingStages
{
    private static readonly Rung[] Ladder =
    [
        new(MeetingStage.Recorded, JobKind.Transcribe, ArtifactKind.DeepgramResponse),
        new(MeetingStage.Transcribed, JobKind.Extract, ArtifactKind.Extraction),
    ];

    private const ArtifactKind Captured = ArtifactKind.Audio;

    private static readonly FrozenDictionary<MeetingStage, JobKind?> Actions = Ladder
        .Select(rung => KeyValuePair.Create(rung.Stage, (JobKind?)rung.Action))
        .Append(KeyValuePair.Create(MeetingStage.Recording, (JobKind?)null))
        .Append(KeyValuePair.Create(MeetingStage.Summarised, (JobKind?)null))
        .ToFrozenDictionary();

    private static readonly FrozenDictionary<MeetingStage, JobKind?> Repeats = new Dictionary<MeetingStage, JobKind?>
    {
        [MeetingStage.Recording] = null,
        [MeetingStage.Recorded] = null,
        [MeetingStage.Transcribed] = null,
        [MeetingStage.Summarised] = JobKind.Extract,
    }.ToFrozenDictionary();

    public static IReadOnlySet<ArtifactKind> Milestones { get; } =
        Ladder.Select(rung => rung.Marker).Append(Captured).ToFrozenSet();

    public static JobKind? Offers(this MeetingStage stage) => Actions.TryGetValue(stage, out var kind)
        ? kind
        : throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown meeting stage.");

    public static JobKind? OffersAgain(this MeetingStage stage) => Repeats.TryGetValue(stage, out var kind)
        ? kind
        : throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown meeting stage.");

    public static MeetingStage Of(IEnumerable<ArtifactKind> artifacts, IEnumerable<JobKind> succeeded)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(succeeded);

        var has = artifacts.ToHashSet();
        var landed = succeeded.ToHashSet();

        for (var rung = Ladder.Length - 1; rung >= 0; rung--)
        {
            if (!has.Contains(Ladder[rung].Marker) && !landed.Contains(Ladder[rung].Action))
            {
                continue;
            }

            return rung + 1 < Ladder.Length ? Ladder[rung + 1].Stage : MeetingStage.Summarised;
        }

        return has.Contains(Captured) ? MeetingStage.Recorded : MeetingStage.Recording;
    }

    public static StageStanding StandingOf(IEnumerable<JobState> states)
    {
        ArgumentNullException.ThrowIfNull(states);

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

    public static bool MayBeTaken(this StageStanding standing) => standing switch
    {
        StageStanding.Offered or StageStanding.Declined => true,
        StageStanding.Underway or StageStanding.StoppedOnAPerson or StageStanding.NothingToDo
            or StageStanding.Running => false,
        _ => throw new ArgumentOutOfRangeException(nameof(standing), standing, "Unknown stage standing."),
    };

    public static bool MayBeLeft(this StageStanding standing) => standing switch
    {
        StageStanding.Offered or StageStanding.Declined or StageStanding.Underway => true,
        StageStanding.StoppedOnAPerson or StageStanding.NothingToDo or StageStanding.Running => false,
        _ => throw new ArgumentOutOfRangeException(nameof(standing), standing, "Unknown stage standing."),
    };

    private readonly record struct Rung(MeetingStage Stage, JobKind Action, ArtifactKind Marker);
}
