namespace MeetingTranscriber.Audio.Spool;

public sealed class SpoolInUseException(string message, Exception innerException)
    : AudioCaptureException(message, innerException);
