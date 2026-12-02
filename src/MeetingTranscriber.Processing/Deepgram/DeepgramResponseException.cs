namespace MeetingTranscriber.Processing.Deepgram;

public sealed class DeepgramResponseException(string message, Exception? innerException = null)
    : Exception(message, innerException);
