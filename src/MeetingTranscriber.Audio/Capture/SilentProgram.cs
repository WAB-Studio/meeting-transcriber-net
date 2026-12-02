using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Capture;

// A followed program that has delivered nothing at all for this long is likely the wrong one.
public static class SilentProgram
{
    public static readonly Duration Waits = Duration.FromSeconds(10);

    public static bool IsSilent(CaptureTarget listening, LevelReading delivered, Duration listeningFor) =>
        listening is CaptureTarget.Program && delivered.IsSilent && listeningFor >= Waits;
}
