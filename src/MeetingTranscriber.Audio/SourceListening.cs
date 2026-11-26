using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio;

public sealed class SourceListening : IDisposable
{
    private readonly WasapiStream stream;
    private readonly SourceMeter meter = new();
    private volatile bool listening = true;

    private SourceListening(CaptureTarget target, WasapiStream stream)
    {
        Target = target;
        this.stream = stream;
    }

    public CaptureTarget Target { get; }

    public bool Listening => listening;

    public static SourceListening Open(CaptureTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var stream = target.Open(carryingOn: null);
        try
        {
            var format = StreamFormat.Of(stream.WaveFormat);

            Levels.EnsureMeterable(format);

            var opened = new SourceListening(target, stream);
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
            DeviceRelease.LetGoOf(stream);
            throw;
        }
    }

    public LevelReading Level() => meter.Read();

    public void Dispose()
    {
        listening = false;
        DeviceRelease.LetGoOf(stream);
    }
}
