using System.Collections.Frozen;

namespace MeetingTranscriber.Domain.Jobs;

public static class JobStates
{
    private static readonly FrozenDictionary<JobState, FrozenSet<JobState>> Moves =
        new Dictionary<JobState, FrozenSet<JobState>>
        {
            [JobState.Pending] = Set(JobState.Running, JobState.AwaitingUser, JobState.Cancelled),

            [JobState.Running] = Set(
                JobState.Succeeded,
                JobState.FailedRetryable,
                JobState.FailedPermanent,
                JobState.AwaitingUser,
                JobState.Cancelled),

            [JobState.AwaitingUser] = Set(JobState.Pending, JobState.Succeeded, JobState.FailedPermanent, JobState.Cancelled),

            [JobState.FailedRetryable] = Set(
                JobState.Running,
                JobState.AwaitingUser,
                JobState.FailedPermanent,
                JobState.Cancelled),

            [JobState.Succeeded] = Set(),
            [JobState.FailedPermanent] = Set(),
            [JobState.Cancelled] = Set(),
        }.ToFrozenDictionary();

    public static IReadOnlySet<JobState> Next(this JobState state) => Moves.TryGetValue(state, out var next)
        ? next
        : throw new JobTransitionException($"Unknown job state '{state}'.");

    public static bool IsTerminal(this JobState state) => state.Next().Count == 0;

    public static bool IsQueued(this JobState state) =>
        state is JobState.Pending or JobState.FailedRetryable;

    public static bool CanMoveTo(this JobState from, JobState to) => from.Next().Contains(to);

    public static void EnsureCanMoveTo(this JobState from, JobState to)
    {
        if (from.CanMoveTo(to))
        {
            return;
        }

        var reachable = from.Next().Count == 0
            ? "nowhere: it is a terminal state"
            : string.Join(", ", from.Next().Order());

        throw new JobTransitionException($"A job in '{from}' cannot move to '{to}'; it reaches {reachable}.");
    }

    private static FrozenSet<JobState> Set(params JobState[] states) => states.ToFrozenSet();
}
