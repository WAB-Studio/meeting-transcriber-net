using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Jobs;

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

    public string? AwaitingReason { get; private set; }

    public UtcTimestamp? NextAttemptAt { get; private set; }

    public static ProcessingJob Queue(
        Guid id,
        Guid meetingId,
        JobKind kind,
        string idempotencyKey,
        UtcTimestamp createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        return new ProcessingJob(idempotencyKey)
        {
            Id = id,
            MeetingId = meetingId,
            Kind = kind,
            State = JobState.Pending,
            CreatedAt = createdAt,
        };
    }

    public bool IsDue(UtcTimestamp now) =>
        State.IsQueued() && (NextAttemptAt is not { } next || next <= now);

    public void Start(UtcTimestamp now)
    {
        if (State.IsQueued() && !IsDue(now))
        {
            throw new JobTransitionException(
                $"A {Kind} job in '{State}' is not due until {NextAttemptAt}, and it is {now}.");
        }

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
        ArgumentException.ThrowIfNullOrWhiteSpace(error);

        MoveTo(JobState.FailedRetryable);
        LastError = error;
        NextAttemptAt = notBefore;
        FinishedAt = null;
    }

    public void FailPermanently(JobFailure failure, string error, UtcTimestamp now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);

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
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        MoveTo(JobState.AwaitingUser);
        AwaitingReason = reason;
        NextAttemptAt = null;
    }

    public void Requeue(UtcTimestamp? notBefore = null)
    {
        MoveTo(JobState.Pending);
        NextAttemptAt = notBefore;
    }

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
            throw new JobTransitionException($"A job in '{State}' cannot move to '{next}'.");
        }

        State = next;
        AwaitingReason = null;
    }
}
