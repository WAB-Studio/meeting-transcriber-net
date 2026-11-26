namespace MeetingTranscriber.Audio;

public class AudioCaptureException : InvalidOperationException
{
    public AudioCaptureException(string message)
        : base(message)
    {
    }

    public AudioCaptureException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
