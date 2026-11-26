using System.Buffers.Binary;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Spool;

// Reads a spool back, possibly one a crash cut off: everything up to the first record that does
// not check out is the recording, and whatever lies past it is counted as discarded.
public sealed class SpoolReader : IDisposable
{
    private readonly FileStream file;

    private SpoolReader(FileStream file, AudioChannel channel, StreamFormat format)
    {
        this.file = file;
        Channel = channel;
        Format = format;
    }

    public AudioChannel Channel { get; }

    public StreamFormat Format { get; }

    public long Discarded { get; private set; }

    public static SpoolReader Open(FileInfo file)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (IOException held) when (File.Exists(file.FullName))
        {
            throw new SpoolInUseException(
                $"'{file.FullName}' is open elsewhere, which on this machine means a recording that "
                + "is still running. What it holds can be read once it stops.", held);
        }

        try
        {
            var header = new byte[BlockSpool.HeaderBytes];
            if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length)
            {
                throw new AudioCaptureException(
                    $"'{file.FullName}' is shorter than a spool's own header, so it names no source "
                    + "and no format. There is no recording in it to recover.");
            }

            if (!header.AsSpan(0, BlockSpool.FileMagic.Length).SequenceEqual(BlockSpool.FileMagic))
            {
                throw new AudioCaptureException($"'{file.FullName}' is not a spool of recorded blocks.");
            }

            var version = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
            if (version != BlockSpool.Version)
            {
                throw new AudioCaptureException(
                    $"'{file.FullName}' is a version {version} spool and this build writes version "
                    + $"{BlockSpool.Version}. Reading the fields it recognises out of a layout that "
                    + "moved would be a recording made up rather than recovered.");
            }

            var stated = BlockSpool.HeaderBytes - BlockSpool.ChecksumBytes;
            if (BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(stated))
                != BlockSpool.Checksum(header.AsSpan(8, stated - 8), []))
            {
                throw new AudioCaptureException(
                    $"'{file.FullName}' does not hash to what its header says. Every sample in it is "
                    + "read through those bytes, so a recording read out of them would be invented.");
            }

            var channel = CapturedAudio.ChannelAt(BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12)));
            var format = Readable(
                file.FullName,
                new StreamFormat(
                    BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16)),
                    BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20)),
                    BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24)),
                    Encoding(file.FullName, BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(28)))));

            return new SpoolReader(stream, channel, format);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public IEnumerable<CapturePacket> Packets()
    {
        file.Position = BlockSpool.HeaderBytes;
        Discarded = 0;

        var magic = new byte[BlockSpool.MagicBytes];
        var header = new byte[BlockSpool.BlockHeaderBytes - BlockSpool.MagicBytes];
        var stretch = new byte[BlockSpool.StretchBytes - BlockSpool.MagicBytes];
        var trailer = new byte[BlockSpool.ChecksumBytes];
        var whole = 0L;
        var format = Format;
        StreamFormat? opening = null;

        while (true)
        {
            if (Read(magic) < magic.Length)
            {
                break;
            }

            if (magic.AsSpan().SequenceEqual(BlockSpool.StretchMagic))
            {
                if (Read(stretch) < stretch.Length || Opening(stretch) is not { } taking)
                {
                    break;
                }

                whole += magic.Length + stretch.Length;
                format = taking;
                opening = taking;
                continue;
            }

            if (!magic.AsSpan().SequenceEqual(BlockSpool.BlockMagic) || Read(header) < header.Length)
            {
                break;
            }

            var samples = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16));
            if (samples is <= 0 or > BlockSpool.MostBytesInABlock
                || (samples % (format.Channels * format.BytesPerSample)) != 0)
            {
                break;
            }

            var body = new byte[samples];
            if (Read(body) < samples || Read(trailer) < trailer.Length)
            {
                break;
            }

            if (BinaryPrimitives.ReadUInt64LittleEndian(trailer) != BlockSpool.Checksum(header, body))
            {
                break;
            }

            whole += magic.Length + header.Length + samples + trailer.Length;
            yield return new CapturePacket(
                Channel,
                BinaryPrimitives.ReadInt64LittleEndian(header),
                MonotonicInstant.FromTicks(BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(8))),
                body,
                (BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20)) & 1) == 1,
                opening);

            opening = null;
        }

        Discarded = file.Length - BlockSpool.HeaderBytes - whole;
    }

    private StreamFormat? Opening(ReadOnlySpan<byte> stretch)
    {
        var said = stretch[..16];
        if (BinaryPrimitives.ReadUInt64LittleEndian(stretch[16..]) != BlockSpool.Checksum(said, []))
        {
            return null;
        }

        return Readable(
            file.Name,
            new StreamFormat(
                BinaryPrimitives.ReadInt32LittleEndian(said),
                BinaryPrimitives.ReadInt32LittleEndian(said[4..]),
                BinaryPrimitives.ReadInt32LittleEndian(said[8..]),
                Encoding(file.Name, BinaryPrimitives.ReadInt32LittleEndian(said[12..]))));
    }

    public void Dispose() => file.Dispose();

    private static StreamFormat Readable(string path, StreamFormat format)
    {
        if (format.SampleRate <= 0 || format.Channels <= 0)
        {
            throw new AudioCaptureException(
                $"'{path}' says its samples arrived at {format.SampleRate} Hz on "
                + $"{format.Channels} channels, which is not a recording.");
        }

        try
        {
            Levels.EnsureSupported(format);
        }
        catch (AudioCaptureException unreadable)
        {
            throw new AudioCaptureException($"'{path}': {unreadable.Message}", unreadable);
        }

        return format;
    }

    private static SampleEncoding Encoding(string path, int stored) =>
        stored == (int)SampleEncoding.Pcm || stored == (int)SampleEncoding.IeeeFloat
            ? (SampleEncoding)stored
            : throw new AudioCaptureException(
                $"'{path}' says its samples are encoded as {stored}, which this build "
                + "cannot read.");

    private int Read(Span<byte> into) => file.ReadAtLeast(into, into.Length, throwOnEndOfStream: false);
}
