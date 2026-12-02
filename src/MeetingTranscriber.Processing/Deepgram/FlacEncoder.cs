using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MeetingTranscriber.Processing.Deepgram;

// Deepgram ends a prerecorded request at ten minutes and the upload counts: a 1h42m WAV (395 MB)
// came back 504, the same audio as FLAC is ~100 MB. Lossless, each channel coded on its own so no
// loopback leaks into the microphone channel. Written here because Media Foundation's FLAC encoder
// resamples to 44.1 kHz.
public static class FlacEncoder
{
    public const string MediaType = "audio/flac";

    private const int BitsPerSample = 16;

    private const int BlockSize = 4096;

    private const int MostOrder = 4;

    private const int MostPartitionOrder = 6;

    private const int MostRiceParameter = 14;

    private const int WaveFormatPcm = 1;

    private const int WaveFormatExtensible = 0xFFFE;

    public static bool TryEncode(Stream wav, Stream into, CancellationToken stopping = default)
    {
        if (Pcm16(wav) is not { } format)
        {
            return false;
        }

        into.Write("fLaC"u8);
        var streamInfoAt = into.Position;
        into.Write(StreamInfo(format, totalSamples: 0, md5: new byte[16]));

        var frameBytes = format.Channels * 2;
        var raw = new byte[BlockSize * frameBytes];
        var channels = new int[format.Channels][];
        for (var channel = 0; channel < channels.Length; channel++)
        {
            channels[channel] = new int[BlockSize];
        }

        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var frame = new BitWriter();
        long left = format.DataBytes / frameBytes;
        long total = 0;
        long number = 0;

        while (left > 0)
        {
            stopping.ThrowIfCancellationRequested();

            var wanted = (int)Math.Min(BlockSize, left) * frameBytes;
            var read = ReadUpTo(wav, raw.AsSpan(0, wanted));
            var samples = read / frameBytes;
            if (samples == 0)
            {
                break;
            }

            var bytes = raw.AsSpan(0, samples * frameBytes);
            md5.AppendData(bytes);

            for (var at = 0; at < samples; at++)
            {
                for (var channel = 0; channel < channels.Length; channel++)
                {
                    channels[channel][at] = BinaryPrimitives.ReadInt16LittleEndian(
                        bytes[(((at * channels.Length) + channel) * 2)..]);
                }
            }

            WriteFrame(frame, channels, samples, format.SampleRate, number, into);
            number++;
            total += samples;
            left -= samples;

            if (samples * frameBytes < wanted)
            {
                break;
            }
        }

        var end = into.Position;
        into.Position = streamInfoAt;
        into.Write(StreamInfo(format, total, md5.GetHashAndReset()));
        into.Position = end;
        into.Flush();
        return true;
    }

    private sealed record WavFormat(int SampleRate, int Channels, long DataBytes);

    private static WavFormat? Pcm16(Stream wav)
    {
        Span<byte> header = stackalloc byte[12];
        if (ReadUpTo(wav, header) < 12 || !header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8))
        {
            return null;
        }

        Span<byte> chunk = stackalloc byte[8];
        WavFormat? format = null;

        while (ReadUpTo(wav, chunk) == 8)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);

            if (chunk[..4].SequenceEqual("data"u8))
            {
                return format is null ? null : format with { DataBytes = size };
            }

            if (chunk[..4].SequenceEqual("fmt "u8) && size is >= 16 and <= 64)
            {
                var fmt = new byte[size];
                if (ReadUpTo(wav, fmt) < size)
                {
                    return null;
                }

                var tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                var channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2));
                var rate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4));
                var bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14));

                if (tag == WaveFormatExtensible && size >= 26)
                {
                    tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(24));
                }

                if (tag != WaveFormatPcm || bits != BitsPerSample || channels is < 1 or > 8 || rate is <= 0 or >= (1 << 20))
                {
                    return null;
                }

                format = new WavFormat(rate, channels, 0);
                wav.Seek(size & 1, SeekOrigin.Current);
                continue;
            }

            wav.Seek(size + (size & 1), SeekOrigin.Current);
        }

        return null;
    }

    private static int ReadUpTo(Stream from, Span<byte> into)
    {
        var read = 0;
        while (read < into.Length)
        {
            var got = from.Read(into[read..]);
            if (got == 0)
            {
                break;
            }

            read += got;
        }

        return read;
    }

    private static byte[] StreamInfo(WavFormat format, long totalSamples, byte[] md5)
    {
        var bits = new BitWriter();
        bits.Write(1, 1);
        bits.Write(0, 7);
        bits.Write(34, 24);
        bits.Write(BlockSize, 16);
        bits.Write(BlockSize, 16);
        bits.Write(0, 24);
        bits.Write(0, 24);
        bits.Write((ulong)format.SampleRate, 20);
        bits.Write((ulong)(format.Channels - 1), 3);
        bits.Write(BitsPerSample - 1, 5);
        bits.Write((ulong)totalSamples, 36);
        foreach (var b in md5)
        {
            bits.Write(b, 8);
        }

        return bits.ToArray();
    }

    private static (ulong Code, ulong Tail, int TailBits) RateCode(int rate) => rate switch
    {
        8_000 => (0b0100, 0, 0),
        16_000 => (0b0101, 0, 0),
        22_050 => (0b0110, 0, 0),
        24_000 => (0b0111, 0, 0),
        32_000 => (0b1000, 0, 0),
        44_100 => (0b1001, 0, 0),
        48_000 => (0b1010, 0, 0),
        96_000 => (0b1011, 0, 0),
        _ when rate % 1000 == 0 && rate / 1000 <= 255 => (0b1100, (ulong)(rate / 1000), 8),
        _ when rate <= 65_535 => (0b1101, (ulong)rate, 16),
        _ when rate % 10 == 0 && rate / 10 <= 65_535 => (0b1110, (ulong)(rate / 10), 16),
        _ => (0b0000, 0, 0),
    };

    private static void WriteFrame(
        BitWriter frame, int[][] channels, int samples, int sampleRate, long number, Stream into)
    {
        frame.Clear();

        frame.Write(0b11111111111110, 14);
        frame.Write(0, 1);
        frame.Write(0, 1);

        frame.Write(samples == BlockSize ? 0b1100UL : 0b0111UL, 4);
        var (rateCode, rateTail, rateTailBits) = RateCode(sampleRate);
        frame.Write(rateCode, 4);
        frame.Write((ulong)(channels.Length - 1), 4);
        frame.Write(0b100, 3);
        frame.Write(0, 1);
        WriteUtf8(frame, number);
        if (samples != BlockSize)
        {
            frame.Write((ulong)(samples - 1), 16);
        }

        frame.Write(rateTail, rateTailBits);

        frame.Write(Crc8(frame.Bytes), 8);

        foreach (var channel in channels)
        {
            WriteSubframe(frame, channel.AsSpan(0, samples));
        }

        frame.PadToByte();
        frame.Write(Crc16(frame.Bytes), 16);
        into.Write(frame.Bytes);
    }

    private static void WriteUtf8(BitWriter bits, long value)
    {
        if (value < 0x80)
        {
            bits.Write((ulong)value, 8);
            return;
        }

        var continuation = value switch
        {
            < 0x800 => 1,
            < 0x10000 => 2,
            < 0x200000 => 3,
            < 0x4000000 => 4,
            < 0x80000000 => 5,
            _ => 6,
        };

        var lead = (0xFF00 >> (continuation + 1)) & 0xFF;
        bits.Write((ulong)(lead | (int)(value >> (6 * continuation))), 8);
        for (var shift = 6 * (continuation - 1); shift >= 0; shift -= 6)
        {
            bits.Write((ulong)(0x80 | ((value >> shift) & 0x3F)), 8);
        }
    }

    private static void WriteSubframe(BitWriter bits, ReadOnlySpan<int> samples)
    {
        if (!samples.ContainsAnyExcept(samples[0]))
        {
            bits.Write(0, 1);
            bits.Write(0b000000, 6);
            bits.Write(0, 1);
            bits.Write((ulong)(samples[0] & 0xFFFF), BitsPerSample);
            return;
        }

        var best = Plan.Verbatim(samples.Length);
        var residual = new long[samples.Length];

        for (var order = 0; order <= MostOrder && order < samples.Length; order++)
        {
            Residual(samples, order, residual);
            var plan = Partitioned(residual.AsSpan(0, samples.Length), order);
            if (plan.Bits < best.Bits)
            {
                best = plan;
            }
        }

        bits.Write(0, 1);
        if (best.Order < 0)
        {
            bits.Write(0b000001, 6);
            bits.Write(0, 1);
            foreach (var sample in samples)
            {
                bits.Write((ulong)(sample & 0xFFFF), BitsPerSample);
            }

            return;
        }

        bits.Write((ulong)(0b001000 | best.Order), 6);
        bits.Write(0, 1);
        for (var at = 0; at < best.Order; at++)
        {
            bits.Write((ulong)(samples[at] & 0xFFFF), BitsPerSample);
        }

        Residual(samples, best.Order, residual);
        bits.Write(0b00, 2);
        bits.Write((ulong)best.PartitionOrder, 4);

        var partitions = 1 << best.PartitionOrder;
        var per = samples.Length >> best.PartitionOrder;
        var at2 = best.Order;
        for (var partition = 0; partition < partitions; partition++)
        {
            var k = best.Parameters[partition];
            var end = (partition + 1) * per;
            bits.Write((ulong)k, 4);
            for (; at2 < end; at2++)
            {
                bits.WriteRice(ZigZag(residual[at2]), k);
            }
        }
    }

    private sealed record Plan(int Order, int PartitionOrder, int[] Parameters, long Bits)
    {
        public static Plan Verbatim(int samples) => new(-1, 0, [], 8 + ((long)samples * BitsPerSample));
    }

    private static void Residual(ReadOnlySpan<int> x, int order, long[] into)
    {
        for (var i = order; i < x.Length; i++)
        {
            into[i] = order switch
            {
                0 => x[i],
                1 => (long)x[i] - x[i - 1],
                2 => (long)x[i] - (2L * x[i - 1]) + x[i - 2],
                3 => (long)x[i] - (3L * x[i - 1]) + (3L * x[i - 2]) - x[i - 3],
                _ => (long)x[i] - (4L * x[i - 1]) + (6L * x[i - 2]) - (4L * x[i - 3]) + x[i - 4],
            };
        }
    }

    private static Plan Partitioned(ReadOnlySpan<long> residual, int order)
    {
        var n = residual.Length;
        var most = 0;
        while (most < MostPartitionOrder && n % (1 << (most + 1)) == 0 && (n >> (most + 1)) > order)
        {
            most++;
        }

        var finest = 1 << most;
        var sums = new ulong[finest];
        var per = n >> most;
        for (var i = order; i < n; i++)
        {
            sums[i / per] += ZigZag(residual[i]);
        }

        Plan? best = null;
        for (var partitionOrder = most; partitionOrder >= 0; partitionOrder--)
        {
            var partitions = 1 << partitionOrder;
            var parameters = new int[partitions];
            long bits = 8 + (BitsPerSample * order) + 2 + 4;
            var size = n >> partitionOrder;

            for (var partition = 0; partition < partitions; partition++)
            {
                var count = size - (partition == 0 ? order : 0);
                var (k, cost) = Rice(sums[partition], count);
                parameters[partition] = k;
                bits += 4 + cost;
            }

            if (best is null || bits < best.Bits)
            {
                best = new Plan(order, partitionOrder, parameters, bits);
            }

            for (var partition = 0; partition < partitions / 2; partition++)
            {
                sums[partition] = sums[2 * partition] + sums[(2 * partition) + 1];
            }
        }

        return best!;
    }

    private static (int K, long Bits) Rice(ulong sum, int count)
    {
        var best = (K: 0, Bits: long.MaxValue);
        for (var k = 0; k <= MostRiceParameter; k++)
        {
            var bits = ((long)count * (k + 1)) + (long)(sum >> k);
            if (bits < best.Bits)
            {
                best = (k, bits);
            }
        }

        return best;
    }

    private static ulong ZigZag(long value) => (ulong)((value << 1) ^ (value >> 63));

    private static byte Crc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1);
            }
        }

        return crc;
    }

    private static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var b in data)
        {
            crc ^= (ushort)(b << 8);
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x8005 : crc << 1);
            }
        }

        return crc;
    }

    private sealed class BitWriter
    {
        private byte[] buffer = new byte[1 << 16];
        private int length;
        private ulong pending;
        private int pendingBits;

        public ReadOnlySpan<byte> Bytes => buffer.AsSpan(0, length);

        public void Clear()
        {
            length = 0;
            pending = 0;
            pendingBits = 0;
        }

        public void Write(ulong value, int count)
        {
            for (var left = count; left > 0;)
            {
                var take = Math.Min(left, 32);
                left -= take;
                var part = (value >> left) & ((1UL << take) - 1);
                pending = (pending << take) | part;
                pendingBits += take;
                while (pendingBits >= 8)
                {
                    pendingBits -= 8;
                    Put((byte)(pending >> pendingBits));
                }
            }
        }

        public void WriteRice(ulong value, int k)
        {
            for (var zeros = value >> k; zeros > 0;)
            {
                var run = (int)Math.Min(zeros, 32);
                Write(0, run);
                zeros -= (ulong)run;
            }

            Write(1, 1);
            if (k > 0)
            {
                Write(value & ((1UL << k) - 1), k);
            }
        }

        public void PadToByte()
        {
            if (pendingBits > 0)
            {
                Write(0, 8 - pendingBits);
            }
        }

        public byte[] ToArray()
        {
            PadToByte();
            return Bytes.ToArray();
        }

        private void Put(byte value)
        {
            if (length == buffer.Length)
            {
                Array.Resize(ref buffer, buffer.Length * 2);
            }

            buffer[length++] = value;
        }
    }
}
