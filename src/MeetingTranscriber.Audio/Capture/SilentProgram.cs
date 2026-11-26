using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Capture;

public static class SilentProgram
{
    public static readonly Duration Waits = Duration.FromSeconds(10);

    public static bool IsSilent(
        CaptureTarget listening,
        LevelReading delivered,
        Duration listeningFor)
    {
        ArgumentNullException.ThrowIfNull(listening);

        return listening is CaptureTarget.Program && delivered.IsSilent && listeningFor >= Waits;
    }
}
