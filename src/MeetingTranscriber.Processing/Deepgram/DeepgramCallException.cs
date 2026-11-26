using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Processing.Deepgram;

public sealed class DeepgramCallException : Exception
{
    public JobFailure? WhyNothingWasCharged { get; }

    public bool MayHaveBeenCharged => WhyNothingWasCharged is null;

    public DeepgramCallException(string message, JobFailure? whyNothingWasCharged)
        : base(message)
    {
        WhyNothingWasCharged = whyNothingWasCharged;
    }

    public DeepgramCallException(string message, JobFailure? whyNothingWasCharged, Exception cause)
        : base(message, cause)
    {
        WhyNothingWasCharged = whyNothingWasCharged;
    }
}
