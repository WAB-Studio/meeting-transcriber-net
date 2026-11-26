namespace MeetingTranscriber.Processing.Deepgram;

public sealed class DeepgramResponseException : Exception
{
    public DeepgramResponseException(string message)
        : base(message)
    {
    }

    public DeepgramResponseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
