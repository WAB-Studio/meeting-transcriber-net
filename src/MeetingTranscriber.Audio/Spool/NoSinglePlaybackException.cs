namespace MeetingTranscriber.Audio.Spool;

public sealed class NoSinglePlaybackException(string message) : AudioCaptureException(message);
