namespace MeetingTranscriber.Audio;

// A refusal from the devices or the spools, worded for a person.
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
