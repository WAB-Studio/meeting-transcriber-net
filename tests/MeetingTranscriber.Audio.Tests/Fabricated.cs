using System.Buffers.Binary;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Tests;

internal static class Fabricated
{
    private const double CounterStartSeconds = 3_600;

    internal static IEnumerable<CapturePacket> Packets(
        AudioChannel channel,
        StreamFormat format,
        double realRate,
        double fromSeconds,
        double untilSeconds,
        Func<double, float> signal,
        int packetFrames = 480,
        Func<long, bool>? delivers = null,
        double jitterMs = 0,
        double countsAtRate = 0)
    {
        var total = (long)((untilSeconds - fromSeconds) * realRate);
        var mono = new float[packetFrames];

        var counts = countsAtRate > 0 ? countsAtRate / format.SampleRate : 1;

        for (long produced = 0; produced + packetFrames <= total; produced += packetFrames)
        {
            if (delivers is not null && !delivers(produced))
            {
                continue;
            }

            for (var frame = 0; frame < packetFrames; frame++)
            {
                mono[frame] = signal(fromSeconds + ((produced + frame) / realRate));
            }

            yield return new CapturePacket(
                channel,
                (long)(produced * counts),
                MonotonicInstant.FromTicks((long)Math.Round(10_000d * (
                    ((CounterStartSeconds + fromSeconds + (produced / realRate)) * 1000)
                    + Jitter(channel, produced, jitterMs)))),
                Encode(mono, format));
        }
    }

    private static double Jitter(AudioChannel channel, long position, double jitterMs)
    {
        if (jitterMs <= 0)
        {
            return 0;
        }

        var scrambled = (ulong)((position + 1) * (((long)channel * 7_919) + 1)) * 2_654_435_761UL;
        return ((((scrambled >> 11) % 2_000) / 1_000d) - 1) * jitterMs;
    }

    internal static IEnumerable<CapturePacket> Merged(
        IEnumerable<CapturePacket> loopback,
        IEnumerable<CapturePacket> microphone,
        double clumpedIntoSeconds = 0)
    {
        var clump = (long)(clumpedIntoSeconds * MonotonicInstant.TicksPerSecond);
        long DeliveredAt(CapturePacket packet) =>
            clump <= 0 ? packet.CapturedAt.Ticks : ((packet.CapturedAt.Ticks + clump - 1) / clump) * clump;

        using var left = loopback.GetEnumerator();
        using var right = microphone.GetEnumerator();
        var hasLeft = left.MoveNext();
        var hasRight = right.MoveNext();

        while (hasLeft || hasRight)
        {
            if (hasLeft && (!hasRight || DeliveredAt(left.Current) <= DeliveredAt(right.Current)))
            {
                yield return left.Current;
                hasLeft = left.MoveNext();
            }
            else
            {
                yield return right.Current;
                hasRight = right.MoveNext();
            }
        }
    }

    internal static IEnumerable<CapturePacket> TakingOver(
        StreamFormat format, IEnumerable<CapturePacket> packets)
    {
        var seam = true;
        foreach (var packet in packets)
        {
            yield return seam ? packet with { Opening = format } : packet;
            seam = false;
        }
    }

    internal static IEnumerable<CapturePacket> Unvouched(
        int head, IEnumerable<CapturePacket> packets, double instead = 0)
    {
        var taken = 0;
        foreach (var packet in packets)
        {
            yield return taken++ < head
                ? packet with
                {
                    TimingIsSound = false,
                    CapturedAt = MonotonicInstant.FromTicks((long)Math.Round(10_000d * (instead))),
                }
                : packet;
        }
    }

    internal static Func<double, float> Bursts(double everySeconds, double lengthMs = 20, float amplitude = 0.9f) =>
        seconds => seconds % everySeconds < lengthMs / 1000 ? amplitude : 0f;

    internal static Func<double, float> Quiet => _ => 0f;

    internal static void Spool(
        DirectoryInfo into,
        AudioChannel channel,
        StreamFormat format,
        IEnumerable<CapturePacket> packets)
    {
        using var writer = SpoolWriter.Create(BlockSpool.FileFor(into, channel), channel, format);
        foreach (var packet in packets)
        {
            writer.Write(packet);
        }
    }

    private static byte[] Encode(ReadOnlySpan<float> mono, StreamFormat format)
    {
        var width = format.BytesPerSample;
        var block = new byte[mono.Length * format.Channels * width];

        for (var frame = 0; frame < mono.Length; frame++)
        {
            for (var channel = 0; channel < format.Channels; channel++)
            {
                var at = block.AsSpan(((frame * format.Channels) + channel) * width, width);
                if (format.Encoding is SampleEncoding.IeeeFloat)
                {
                    BinaryPrimitives.WriteSingleLittleEndian(at, mono[frame]);
                }
                else
                {
                    BinaryPrimitives.WriteInt16LittleEndian(
                        at, (short)Math.Clamp(MathF.Round(mono[frame] * short.MaxValue), short.MinValue, short.MaxValue));
                }
            }
        }

        return block;
    }
}
