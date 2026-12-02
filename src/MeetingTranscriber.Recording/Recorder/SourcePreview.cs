using System.Runtime.InteropServices;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Recording.Recorder;

// The chosen microphone and source opened to be metered before a meeting starts. Each opens on
// its own, so a refused microphone does not take the program's meter with it. Two process
// loopbacks at once are not assumed to work, so the window disposes this before recording.
// Open and Dispose wait on devices: off the UI thread.
public sealed class SourcePreview : IDisposable
{
    private SourceMonitor[] open;

    private SourcePreview(SourceMonitor[] open, IReadOnlyList<string> refused)
    {
        this.open = open;
        Refused = refused;
    }

    public bool AnySourceEnded => Volatile.Read(ref open).Any(listening => !listening.Listening);

    public IReadOnlyList<string> Refused { get; }

    public static SourcePreview Open(AudioDevice? microphone, RecorderSource? source)
    {
        List<CaptureTarget> wanted = [];

        if (source is not null)
        {
            wanted.Add(CaptureTarget.Loopback(source.Follow));
        }

        if (microphone is not null)
        {
            wanted.Add(new CaptureTarget.Microphone(microphone));
        }

        List<SourceMonitor> opened = [];
        List<string> refused = [];

        try
        {
            foreach (var target in wanted)
            {
                try
                {
                    opened.Add(SourceMonitor.Open(target));
                }
                catch (Exception cannot) when (cannot is AudioCaptureException or COMException)
                {
                    refused.Add($"'{target.Name}' could not be listened to: {cannot.Message}");
                }
            }
        }
        catch
        {
            // A program loopback left running would collide with the meeting's own.
            new SourcePreview([.. opened], refused).Dispose();
            throw;
        }

        return new SourcePreview([.. opened], refused);
    }

    // Each source's level in channel order; reading empties it.
    public IReadOnlyList<ChannelReading> Read() =>
    [
        .. Volatile.Read(ref open)
            .OrderBy(listening => CapturedAudio.IndexOf(listening.Target.Channel))
            .Select(listening => ChannelReading.Of(
                listening.Target, listening.Level(), stoppedAt: null, opened: listening.Target)),
    ];

    // Never throws: a device that will not let go here is one the meeting finds out about.
    public void Dispose()
    {
        foreach (var listening in Interlocked.Exchange(ref open, []))
        {
            try
            {
                listening.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
