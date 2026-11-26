using System.Runtime.InteropServices;

namespace MeetingTranscriber.Audio;

public sealed class DeviceRelease : IDisposable
{
    private readonly Thread thread;

    private DeviceRelease(string name, Action release) =>
        thread = new Thread(() => Run(release)) { IsBackground = true, Name = name };

    public bool Abandoned { get; private set; }

    public static DeviceRelease Of(string name, Action release)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(release);

        var releasing = new DeviceRelease(name, release);
        releasing.thread.Start();
        return releasing;
    }

    public static void LetGoOf(IDisposable? handle)
    {
        try
        {
            handle?.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        Abandoned = !thread.Join(Abandoned ? TimeSpan.Zero : CaptureLoop.StopsWithin);
    }

    private static void Run(Action release)
    {
        try
        {
            release();
        }
        catch
        {
        }
    }
}
