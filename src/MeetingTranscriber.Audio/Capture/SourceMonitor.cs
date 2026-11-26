using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Capture;

public sealed class SourceMonitor : IDisposable
{
    private readonly WasapiStream stream;
    private readonly SourceMeter meter = new();
    private volatile bool listening = true;

    private SourceMonitor(CaptureTarget target, WasapiStream stream)
    {
        Target = target;
        this.stream = stream;
    }

    public CaptureTarget Target { get; }

    public bool Listening => listening;

    public static SourceMonitor Open(CaptureTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var stream = target.Open(carryingOn: null);
        try
        {
            var format = StreamFormat.Of(stream.WaveFormat);

            Levels.EnsureSupported(format);

            var opened = new SourceMonitor(target, stream);
            stream.Start(
                packet =>
                {
                    if (packet.Samples.Length > 0)
                    {
                        opened.meter.Add(Levels.Peak(packet.Samples.Span, format));
                    }
                },
                _ => opened.listening = false);
            return opened;
        }
        catch
        {
            DeviceRelease.DisposeQuietly(stream);
            throw;
        }
    }

    public LevelReading Level() => meter.Read();

    public void Dispose()
    {
        listening = false;
        DeviceRelease.DisposeQuietly(stream);
    }
}
