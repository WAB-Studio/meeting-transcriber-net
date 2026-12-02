using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Devices;

// Releasing a WASAPI client is a synchronous driver call that can wedge like any other, so it
// runs on its own thread and is waited on once, within the deadline.
public sealed class DeviceRelease : IDisposable
{
    private readonly Thread thread;
    private bool abandoned;

    private DeviceRelease(Action release) => thread = new Thread(() =>
    {
        try
        {
            release();
        }
        catch
        {
        }
    })
    {
        IsBackground = true,
    };

    public static DeviceRelease Start(string name, Action release)
    {
        var releasing = new DeviceRelease(release);
        releasing.thread.Name = name;
        releasing.thread.Start();
        return releasing;
    }

    // For handles let go of on the way out of a failure, whose own exception is the one to report.
    public static void DisposeQuietly(IDisposable? handle)
    {
        try
        {
            handle?.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose() => abandoned = !thread.Join(abandoned ? TimeSpan.Zero : CaptureLoop.StopsWithin);
}
