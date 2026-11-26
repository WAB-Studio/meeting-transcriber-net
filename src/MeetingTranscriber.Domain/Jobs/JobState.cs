namespace MeetingTranscriber.Domain.Jobs;

public enum JobState
{
    Pending = 1,
    Running = 2,

    AwaitingUser = 3,

    Succeeded = 4,
    FailedRetryable = 5,
    FailedPermanent = 6,
    Cancelled = 7,
}
