using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Devices;

public static class ReplacedDevice
{
    public static bool IsFollowed(CaptureTarget listening, bool ended)
    {
        ArgumentNullException.ThrowIfNull(listening);

        return ended && listening is CaptureTarget.Microphone;
    }

    public static bool IsWorthTrying(AudioDevice replacement, string? lastTried, bool broughtNothing)
    {
        ArgumentNullException.ThrowIfNull(replacement);

        return !broughtNothing
            || !string.Equals(replacement.Id, lastTried, StringComparison.OrdinalIgnoreCase);
    }
}
