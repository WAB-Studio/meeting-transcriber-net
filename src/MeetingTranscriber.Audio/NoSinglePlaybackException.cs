namespace MeetingTranscriber.Audio;

public sealed class NoSinglePlaybackException : AudioCaptureException
{
    public NoSinglePlaybackException(string message)
        : base(message)
    {
    }

    public NoSinglePlaybackException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
