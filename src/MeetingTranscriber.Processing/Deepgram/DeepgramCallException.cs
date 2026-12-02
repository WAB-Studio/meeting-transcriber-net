using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Processing.Deepgram;

// WhyNothingWasCharged is null when the call may already have been paid for: such a job is
// never sent again on its own.
public sealed class DeepgramCallException(string message, JobFailure? whyNothingWasCharged, Exception? cause = null)
    : Exception(message, cause)
{
    public JobFailure? WhyNothingWasCharged { get; } = whyNothingWasCharged;
}
