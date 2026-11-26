using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;

using NAudio.Wave;

namespace MeetingTranscriber.Audio.Spool;

// One source's spool: a checksummed header with its format, then one self-contained block per
// packet. A WAV's length lives in a header written on close, which a crash never reaches; here the
// last whole block is the end of the file, so a recording cut off keeps every block that landed.
// Layout (little endian):
//   header  "MTBLOCKS" | version | channel | rate | channels | bits | encoding | fnv1a64
//   block   "BLK1" | device position (i64) | QPC ticks (i64) | bytes (i32) | vouched (i32) | samples | fnv1a64
//   stretch "STR1" | rate | channels | bits | encoding | fnv1a64   (the source changed device here)
public static class BlockSpool
{
    public const int Version = 2;

    public const int HeaderBytes = 40;

    public const int BlockHeaderBytes = 28;

    public const int StretchBytes = MagicBytes + 16 + ChecksumBytes;

    public const int MagicBytes = 4;

    public const int ChecksumBytes = 8;

    // Far above any real packet: it stops a length read out of a torn tail from allocating garbage.
    internal const int MostBytesInABlock = 16 * 1024 * 1024;

    internal static ReadOnlySpan<byte> FileMagic => "MTBLOCKS"u8;

    internal static ReadOnlySpan<byte> BlockMagic => "BLK1"u8;

    internal static ReadOnlySpan<byte> StretchMagic => "STR1"u8;

    public static FileInfo FileFor(DirectoryInfo folder, AudioChannel channel) =>
        new(Path.Combine(folder.FullName, $"{channel.ToString().ToLowerInvariant()}{RecordingFiles.BlocksExtension}"));

    public static FileInfo PlaybackFor(FileInfo blocks) =>
        new(Path.ChangeExtension(blocks.FullName, RecordingFiles.PlaybackExtension));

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
        using var spool = SpoolReader.Open(blocks);

        try
        {
            var written = 0;
            using (var writer = new WaveFileWriter(wav.FullName, WaveFormatOf(spool.Format)))
            {
                foreach (var packet in spool.Packets())
                {
                    // A WAV is one format; a source that changed device mid meeting is only whole in
                    // the meeting's own audio, which the timeline resamples onto one rate.
                    if (packet.Opening is { } stretch && stretch != spool.Format)
                    {
                        throw new NoSinglePlaybackException(
                            $"'{blocks.Name}' hands over {spool.Format} and then {stretch}, because "
                            + "the device feeding it changed while the meeting was running, so "
                            + $"'{wav.Name}' cannot hold both. Both stretches stay in '{blocks.Name}', "
                            + $"and '{MeetingAudio.FileName}' holds them as one recording.");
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

    // A capture holds its spool open for writing; nothing else does.
    public static bool IsStillBeingWritten(FileInfo blocks)
    {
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

    // Best effort: runs on the way out of a failure whose own exception is the one worth reporting.
    public static void Erase(FileInfo file)
    {
        try
        {
            File.Delete(file.FullName);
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

    internal static WaveFormat WaveFormatOf(StreamFormat format) =>
        format.Encoding is SampleEncoding.IeeeFloat
            ? WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels)
            : new WaveFormat(format.SampleRate, format.BitsPerSample, format.Channels);
}

public sealed record Replayed(StreamFormat Format, int Blocks, long Discarded);
