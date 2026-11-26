namespace MeetingTranscriber.Audio.Devices;

public sealed class DeviceQuestion
{
    private DeviceQuestion(string asked) => Asked = asked;

    public static DeviceQuestion Microphones { get; } = new("the microphones on this machine");

    public static DeviceQuestion PlaybackDevice { get; } =
        new("the device this machine plays through");

    public static DeviceQuestion ProgramsPlaying { get; } =
        new("which programs are playing sound on this machine");

    public static DeviceQuestion DeviceChanges { get; } =
        new("being told when this machine's devices change");

    public string Asked { get; }
}
