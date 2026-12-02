using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Timeline;

// Where one source's packets sit, in the frames it hands over. A shared-mode client is handed the
// format it asked for, converted, but the device position beside it is not: a 16 kHz webcam
// opened at 48 kHz hands over 480 frames a packet and advances its counter by 160. A counter in
// the client's frames never advances by less than what was handed over, so a position short of
// where the last packet ended is the detection. From there the source is placed by the clock for
// a second while the counter's advance over the frames handed over is summed; if that ratio lands
// within half a percent of a rate in the table below the label, the counter is rescaled by it,
// and otherwise it is given up and the clock places the rest of the source.
internal sealed class SourcePositions
{
    private const double Tolerance = 0.005;

    // The rates audio hardware is built to count in. Snapping to one is how a unit is told from drift.
    private static readonly int[] CountingRates =
        [8_000, 11_025, 12_000, 16_000, 22_050, 24_000, 32_000, 44_100, 48_000, 88_200, 96_000, 176_400];

    private readonly int sampleRate;
    private readonly FramePositions placed;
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
        this.sampleRate = sampleRate;
        placed = new FramePositions(sampleRate);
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

    // Called once per packet in device order. The clock's placement is kept in step on every packet,
    // so there is a position to carry on from the moment the counter is found wrong.
    internal long For(CapturePacket packet, int frames)
    {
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
