using System.Buffers.Binary;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;

using NAudio.Wave;

namespace MeetingTranscriber.Audio;

public static class BlockSpool
{
    public const string Extension = RecordingFiles.BlocksExtension;

    public const int Version = 2;

    public const int HeaderBytes = 40;

    public const int BlockHeaderBytes = 28;

    public const int StretchBytes = MagicBytes + 16 + ChecksumBytes;

    public const int MagicBytes = 4;

    public const int ChecksumBytes = 8;

    internal const int MostBytesInABlock = 16 * 1024 * 1024;

    internal static ReadOnlySpan<byte> FileMagic => "MTBLOCKS"u8;

    internal static ReadOnlySpan<byte> BlockMagic => "BLK1"u8;

    internal static ReadOnlySpan<byte> StretchMagic => "STR1"u8;

    public static FileInfo FileFor(DirectoryInfo folder, AudioChannel channel)
    {
        ArgumentNullException.ThrowIfNull(folder);
        CapturedAudio.IndexOf(channel);

        return new FileInfo(Path.Combine(
            folder.FullName, $"{channel.ToString().ToLowerInvariant()}{Extension}"));
    }

    public static FileInfo PlaybackFor(FileInfo blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);

        return new FileInfo(Path.ChangeExtension(blocks.FullName, RecordingFiles.PlaybackExtension));
    }

    public static void EnsureNothingRecordedIn(DirectoryInfo folder)
    {
        var taken = new[] { AudioChannel.Loopback, AudioChannel.Microphone }
            .Select(channel => FileFor(folder, channel))
            .SelectMany(blocks => new[] { blocks, PlaybackFor(blocks) })
            .Append(MeetingAudio.In(folder))
            .Append(SpoolManifest.In(folder))
            .Append(SpoolChanges.In(folder))
            .FirstOrDefault(file => file.Exists);

        if (taken is not null)
        {
            throw new AudioCaptureException(
                $"'{taken.FullName}' is already there, and a recording is not written over another "
                + "one. Record into a folder of its own, or move what is in this one.");
        }
    }

    public static Replayed ToWav(FileInfo blocks) => ToWav(blocks, PlaybackFor(blocks));

    public static Replayed ToWav(FileInfo blocks, FileInfo wav)
    {
        ArgumentNullException.ThrowIfNull(wav);

        using var spool = SpoolReader.Open(blocks);

        try
        {
            var written = 0;
            using (var writer = new WaveFileWriter(wav.FullName, WaveFormatOf(spool.Format)))
            {
                foreach (var packet in spool.Packets())
                {
                    if (packet.Opening is { } stretch && stretch != spool.Format)
                    {
                        throw new NoSinglePlaybackException(
                            $"'{blocks.Name}' hands over {spool.Format} and then {stretch}, because "
                            + "the device feeding it changed while the meeting was running. One "
                            + $"device's audio is one format all the way down, so '{wav.Name}' "
                            + $"cannot hold both. Both stretches are in '{blocks.Name}' and stay "
                            + $"there; what holds them as one recording is '{MeetingAudio.FileName}', "
                            + "which is made from them when the meeting is finished or when a "
                            + "recording waiting in the folder is kept.");
                    }

                    writer.Write(packet.Samples.Span);
                    written++;
                }
            }

            return new Replayed(spool.Format, written, spool.Discarded);
        }
        catch
        {
            Erase(wav);
            throw;
        }
    }

    public static bool IsStillBeingWritten(FileInfo blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);

        try
        {
            using var reading = new FileStream(
                blocks.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return File.Exists(blocks.FullName);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void Erase(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        try
        {
            file.Refresh();
            if (file.Exists)
            {
                File.Delete(file.FullName);
            }
        }
        catch (Exception left) when (left is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static ulong Checksum(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        const ulong Basis = 14_695_981_039_346_656_037;
        const ulong Prime = 1_099_511_628_211;

        var hash = Basis;
        foreach (var value in first)
        {
            hash = (hash ^ value) * Prime;
        }

        foreach (var value in second)
        {
            hash = (hash ^ value) * Prime;
        }

        return hash;
    }

    internal static WaveFormat WaveFormatOf(StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        return format.Encoding is SampleEncoding.IeeeFloat
            ? WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels)
            : new WaveFormat(format.SampleRate, format.BitsPerSample, format.Channels);
    }
}

public sealed record Replayed(StreamFormat Format, int Blocks, long Discarded);
