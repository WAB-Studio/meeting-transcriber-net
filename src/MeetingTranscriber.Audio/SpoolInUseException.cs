namespace MeetingTranscriber.Audio;

public sealed class SpoolInUseException : AudioCaptureException
{
    public SpoolInUseException(string message)
        : base(message)
    {
    }

    public SpoolInUseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
