using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

// Windows neither answered nor refused within the deadline: a driver or the audio service is stuck.
// The thread inside it is abandoned, never waited on again.
public sealed class AudioDeviceWedgedException : AudioCaptureException
{
    public AudioDeviceWedgedException(string message)
        : base(message)
    {
    }

    public AudioDeviceWedgedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public static AudioDeviceWedgedException NoAnswerFrom(string device) =>
        new($"The {device} did not answer within {CaptureLoop.StopsWithin.TotalSeconds:0} seconds, "
            + "and it did not refuse either. It stays held until this application is restarted.");

    public static AudioDeviceWedgedException NoAnswerAbout(string asked) =>
        new($"Windows has not answered about {asked} in {CaptureLoop.StopsWithin.TotalSeconds:0} "
            + "seconds, and it has not refused either. It is not asked that again until the "
            + "question comes back.");
}
