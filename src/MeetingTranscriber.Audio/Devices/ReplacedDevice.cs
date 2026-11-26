using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Devices;

public static class ReplacedDevice
{
    public static bool IsFollowed(CaptureTarget listening, bool ended)
    {
        return ended && listening is CaptureTarget.Microphone;
    }

    public static bool IsWorthTrying(AudioDevice replacement, string? lastTried, bool broughtNothing)
    {
        return !broughtNothing
            || !string.Equals(replacement.Id, lastTried, StringComparison.OrdinalIgnoreCase);
    }
}
