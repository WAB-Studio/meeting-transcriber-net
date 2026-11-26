using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

internal sealed class SourcePositions
{
    private const double Tolerance = 0.005;

    private static readonly int[] CountingRates =
        [8_000, 11_025, 12_000, 16_000, 22_050, 24_000, 32_000, 44_100, 48_000, 88_200, 96_000, 176_400];

    private readonly int sampleRate;
    private FramePositions? placed;
    private long origin;
    private long next;
    private bool started;
    private Phase phase;

    private long previousDevice;
    private int previousFrames;
    private long advanced;
    private long handedOver;

    private int countingRate;
    private long anchorDevice;
    private long anchorPlaced;

    internal SourcePositions(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        this.sampleRate = sampleRate;
    }

    private enum Phase
    {
        Trusted,

        Window,

        Rescaled,

        GivenUp,
    }

    internal bool CounterGivenUp => phase is Phase.GivenUp;

    internal bool CounterUndecided => phase is Phase.Window;

    internal long For(CapturePacket packet, int frames)
    {
        ArgumentNullException.ThrowIfNull(packet);

        placed ??= new FramePositions(sampleRate);
        var elsewhere = origin + placed.For(packet.CapturedAt, packet.TimingIsSound, frames);

        if (!started)
        {
            started = true;
            origin = packet.DevicePosition;
            next = packet.DevicePosition + frames;
            return packet.DevicePosition;
        }

        if (phase == Phase.Trusted && packet.DevicePosition < next)
        {
            phase = Phase.Window;
            previousDevice = packet.DevicePosition;
            previousFrames = frames;
        }
        else if (phase == Phase.Window)
        {
            advanced += packet.DevicePosition - previousDevice;
            handedOver += previousFrames;
            previousDevice = packet.DevicePosition;
            previousFrames = frames;
        }

        var byTheClock = Math.Max(elsewhere, next);
        long where;

        switch (phase)
        {
            case Phase.Window:
                where = byTheClock;

                if (handedOver >= sampleRate)
                {
                    DecideTheRate(packet.DevicePosition, where);
                }

                break;
            case Phase.Rescaled:
                var rescaled = anchorPlaced
                    + (long)Math.Round((packet.DevicePosition - anchorDevice) * (double)sampleRate / countingRate);

                if (rescaled < next - UnitInFrames())
                {
                    phase = Phase.GivenUp;
                    where = byTheClock;
                }
                else
                {
                    where = Math.Max(rescaled, next);
                }

                break;
            case Phase.GivenUp:
                where = byTheClock;
                break;
            default:
                where = packet.DevicePosition;
                break;
        }

        next = where + frames;

        return where;
    }

    private long UnitInFrames() => (sampleRate + countingRate - 1) / countingRate;

    private void DecideTheRate(long device, long placedAt)
    {
        var candidate = sampleRate * (double)advanced / handedOver;
        var best = 0;
        var bestOff = double.MaxValue;

        foreach (var rate in CountingRates)
        {
            var off = Math.Abs(candidate - rate);

            if (rate < sampleRate && off <= rate * Tolerance && off < bestOff)
            {
                best = rate;
                bestOff = off;
            }
        }

        if (best == 0)
        {
            phase = Phase.GivenUp;
            return;
        }

        phase = Phase.Rescaled;
        countingRate = best;
        anchorDevice = device;
        anchorPlaced = placedAt;
    }
}
