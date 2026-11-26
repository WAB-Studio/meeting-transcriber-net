namespace MeetingTranscriber.Domain.Jobs;

public sealed class JobTransitionException : InvalidOperationException
{
    public JobTransitionException(string message)
        : base(message)
    {
    }

    public JobTransitionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
