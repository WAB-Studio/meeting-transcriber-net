using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Jobs;

// The only thing allowed to move a job: the attempt count, schedule and error change with the
// state here, which is why the setters are private.
public class ProcessingJob
{
    private ProcessingJob(string idempotencyKey) => IdempotencyKey = idempotencyKey;

    public Guid Id { get; private set; }

    public Guid MeetingId { get; private set; }

    public JobKind Kind { get; private set; }

    public JobState State { get; private set; } = JobState.Pending;

    public int Attempt { get; private set; }

    public string IdempotencyKey { get; private set; }

    public UtcTimestamp CreatedAt { get; private set; }

    public UtcTimestamp? StartedAt { get; private set; }

    public UtcTimestamp? FinishedAt { get; private set; }

    public string? LastError { get; private set; }

    public JobFailure? Failure { get; private set; }

    // Why a person has to act (a cost to approve, a restart mid-attempt). Kept apart from
    // LastError because neither is a failure.
    public string? AwaitingReason { get; private set; }

    public UtcTimestamp? NextAttemptAt { get; private set; }

    public static ProcessingJob Queue(
        Guid id,
        Guid meetingId,
        JobKind kind,
        string idempotencyKey,
        UtcTimestamp createdAt) => new(idempotencyKey)
        {
            Id = id,
            MeetingId = meetingId,
            Kind = kind,
            State = JobState.Pending,
            CreatedAt = createdAt,
        };

    // Never true for AwaitingUser: the runner only starts what is queued and due.
    public bool IsDue(UtcTimestamp now) =>
        State.IsQueued() && (NextAttemptAt is not { } next || next <= now);

    public void Start(UtcTimestamp now)
    {
        MoveTo(JobState.Running);
        Attempt++;
        StartedAt = now;
        FinishedAt = null;
        NextAttemptAt = null;
        LastError = null;
    }

    public void Succeed(UtcTimestamp now)
    {
        MoveTo(JobState.Succeeded);
        FinishedAt = now;
        NextAttemptAt = null;
        LastError = null;
    }

    public void FailRetryable(string error, UtcTimestamp notBefore)
    {
        MoveTo(JobState.FailedRetryable);
        LastError = error;
        NextAttemptAt = notBefore;
        FinishedAt = null;
    }

    public void FailPermanently(JobFailure failure, string error, UtcTimestamp now)
    {
        MoveTo(JobState.FailedPermanent);
        Failure = failure;
        LastError = error;
        FinishedAt = now;
        NextAttemptAt = null;
    }

    public void Cancel(UtcTimestamp now)
    {
        MoveTo(JobState.Cancelled);
        FinishedAt = now;
        NextAttemptAt = null;
    }

    public void AwaitUser(string reason)
    {
        MoveTo(JobState.AwaitingUser);
        AwaitingReason = reason;
        NextAttemptAt = null;
    }

    public void Requeue()
    {
        MoveTo(JobState.Pending);
    }

    // A job still Running after a restart was cut off mid-attempt. Whether the call (and its
    // charge) went through cannot be known, so it stops on a person instead of being re-sent.
    public bool RecoverAfterRestart()
    {
        if (State is not JobState.Running)
        {
            return false;
        }

        AwaitUser($"A restart found this {Kind} job still running; whether attempt {Attempt} landed is unknown.");
        return true;
    }

    private void MoveTo(JobState next)
    {
        if (!State.CanMoveTo(next))
        {
            throw new InvalidOperationException($"A job in '{State}' cannot move to '{next}'.");
        }

        State = next;
        AwaitingReason = null;
    }
}
