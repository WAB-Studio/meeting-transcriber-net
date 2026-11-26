namespace MeetingTranscriber.Audio.Devices;

public static class DeviceOpen
{
    public static T Answering<T>(string device, Func<T> open)
    {
        return TimedCall.Answering(device, open, () => AudioDeviceWedgedException.NoAnswerFrom(device));
    }
}
