using System.Buffers.Binary;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

public sealed class SpoolWriter : IDisposable
{
    private readonly FileStream file;
    private readonly AudioChannel channel;

    private int frameBytes;
    private byte[] block;
    private long bytes;

    private SpoolWriter(FileStream file, AudioChannel channel, int frameBytes)
    {
        this.file = file;
        this.channel = channel;
        this.frameBytes = frameBytes;
        block = new byte[BlockSpool.BlockHeaderBytes + 8192 + BlockSpool.ChecksumBytes];
    }

    public long Bytes => Interlocked.Read(ref bytes);

    public static SpoolWriter Create(FileInfo file, AudioChannel channel, StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(format);
        CapturedAudio.IndexOf(channel);

        FileStream stream;
        try
        {
            stream = new FileStream(
                file.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.Read, bufferSize: 1);
        }
        catch (IOException taken) when (File.Exists(file.FullName))
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' is already there, and a recording is not written over another one.", taken);
        }

        try
        {
            var header = new byte[BlockSpool.HeaderBytes];
            BlockSpool.FileMagic.CopyTo(header);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), BlockSpool.Version);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), CapturedAudio.IndexOf(channel));
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), format.SampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), format.Channels);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(24), format.BitsPerSample);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), (int)format.Encoding);

            BinaryPrimitives.WriteUInt64LittleEndian(
                header.AsSpan(BlockSpool.HeaderBytes - BlockSpool.ChecksumBytes),
                BlockSpool.Checksum(header.AsSpan(8, BlockSpool.HeaderBytes - BlockSpool.ChecksumBytes - 8), []));
            stream.Write(header);

            return new SpoolWriter(stream, channel, format.Channels * format.BytesPerSample);
        }
        catch
        {
            try
            {
                stream.Dispose();
            }
            finally
            {
                BlockSpool.Erase(file);
            }

            throw;
        }
    }

    public void Write(CapturePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        if (packet.Channel != channel)
        {
            throw new AudioContractException(
                $"A {packet.Channel} packet reached the {channel} spool. A block file holds one "
                + "source, and the two would be read back as each other's.");
        }

        var samples = packet.Samples.Span;
        if (samples.IsEmpty)
        {
            throw new AudioContractException(
                $"A {channel} packet carried no samples. A block with nothing in it says a device "
                + "produced a stretch of no audio, which is not something that happens.");
        }

        var frame = packet.Opening is { } declared
            ? declared.Channels * declared.BytesPerSample
            : frameBytes;

        if (frame <= 0 || (samples.Length % frame) != 0)
        {
            throw new AudioContractException(
                $"A {channel} packet of {samples.Length} bytes is not whole frames of {frame} "
                + "bytes, so it is not what this source's device hands over.");
        }

        if (packet.Opening is { } opening)
        {
            Stretch(opening);
        }

        var length = BlockSpool.BlockHeaderBytes + samples.Length + BlockSpool.ChecksumBytes;
        if (block.Length < length)
        {
            block = new byte[length];
        }

        var whole = block.AsSpan(0, length);
        BlockSpool.BlockMagic.CopyTo(whole);
        BinaryPrimitives.WriteInt64LittleEndian(whole[4..], packet.DevicePosition);
        BinaryPrimitives.WriteInt64LittleEndian(whole[12..], packet.CapturedAt.Ticks);
        BinaryPrimitives.WriteInt32LittleEndian(whole[20..], samples.Length);
        BinaryPrimitives.WriteInt32LittleEndian(whole[24..], packet.TimingIsSound ? 1 : 0);
        samples.CopyTo(whole[BlockSpool.BlockHeaderBytes..]);

        BinaryPrimitives.WriteUInt64LittleEndian(
            whole[(length - BlockSpool.ChecksumBytes)..],
            BlockSpool.Checksum(whole[4..BlockSpool.BlockHeaderBytes], samples));

        file.Write(whole);
        Interlocked.Add(ref bytes, samples.Length);
    }

    private void Stretch(StreamFormat opening)
    {
        var frame = opening.Channels * opening.BytesPerSample;
        if (frame <= 0)
        {
            throw new AudioContractException(
                $"The {channel} source was handed over to a device at {opening}, whose frames are "
                + $"{frame} bytes. Nothing a device produces is whole frames of that.");
        }

        var record = new byte[BlockSpool.StretchBytes];
        BlockSpool.StretchMagic.CopyTo(record);

        var said = record.AsSpan(BlockSpool.MagicBytes, 16);
        BinaryPrimitives.WriteInt32LittleEndian(said, opening.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(said[4..], opening.Channels);
        BinaryPrimitives.WriteInt32LittleEndian(said[8..], opening.BitsPerSample);
        BinaryPrimitives.WriteInt32LittleEndian(said[12..], (int)opening.Encoding);
        BinaryPrimitives.WriteUInt64LittleEndian(
            record.AsSpan(BlockSpool.StretchBytes - BlockSpool.ChecksumBytes),
            BlockSpool.Checksum(said, []));

        file.Write(record);
        frameBytes = frame;
    }

    public void Flush() => file.Flush();

    public void Dispose() => file.Dispose();
}
