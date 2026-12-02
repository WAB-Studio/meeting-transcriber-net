using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;

namespace MeetingTranscriber.Audio.Files;

public sealed record AudioOnDisk(StreamFormat Format, long Frames)
{
    public Duration Length => Duration.FromSeconds((double)Frames / Format.SampleRate);
}

// WAV files somebody brings from outside: their header is checked against itself, and their
// length is counted off the samples actually there rather than taken from the header.
public static class AudioFiles
{
    public const int OneTrack = 1;

    private const int Batch = 4096;

    public static StreamFormat FormatOf(FileInfo file)
    {
        using var wav = Open(file);
        return Shape(wav, out _);
    }

    public static AudioOnDisk Read(FileInfo file)
    {
        using var wav = Open(file);
        var format = Shape(wav, out var frameBytes);

        var block = new byte[frameBytes * Batch];
        var bytes = 0L;
        int read;
        while ((read = wav.Read(block, 0, block.Length)) > 0)
        {
            bytes += read;
        }

        return new AudioOnDisk(format, bytes / frameBytes);
    }

    // Averages every channel into one 16-bit track at the file's own rate.
    public static AudioOnDisk MixDownToOneTrack(FileInfo file, FileInfo into)
    {
        using var wav = Open(file);
        var source = Shape(wav, out var frameBytes);
        var track = new StreamFormat(source.SampleRate, OneTrack, CapturedAudio.BitsPerSample, SampleEncoding.Pcm);

        try
        {
            var frames = 0L;
            using (var writer = new WaveFileWriter(into.FullName, BlockSpool.WaveFormatOf(track)))
            {
                var block = new byte[frameBytes * Batch];
                var mono = new float[Batch];
                var pcm = new short[Batch];

                int read;
                while ((read = wav.Read(block, 0, block.Length)) > 0)
                {
                    var count = read / frameBytes;
                    Samples.ToMono(block.AsSpan(0, count * frameBytes), source, mono);
                    Samples.ToPcm16(mono.AsSpan(0, count), pcm);
                    writer.Write(MemoryMarshal.AsBytes(pcm.AsSpan(0, count)));
                    frames += count;

                    // A torn last frame is the end of the audio.
                    if (count * frameBytes != read)
                    {
                        break;
                    }
                }
            }

            return new AudioOnDisk(track, frames);
        }
        catch
        {
            BlockSpool.Erase(into);
            throw;
        }
    }

    internal static WaveFileReader Open(FileInfo file)
    {
        try
        {
            return new WaveFileReader(file.FullName);
        }
        catch (Exception unreadable)
            when (unreadable is FormatException or InvalidDataException or EndOfStreamException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' does not read as a WAV file, and WAV is the only container "
                + $"this application opens: {unreadable.Message}");
        }
    }

    private static StreamFormat Shape(WaveFileReader wav, out int frameBytes)
    {
        var format = StreamFormat.Of(wav.WaveFormat);
        frameBytes = format.Channels * format.BytesPerSample;

        if (frameBytes <= 0 || frameBytes != wav.WaveFormat.BlockAlign || format.SampleRate <= 0)
        {
            throw new AudioCaptureException(
                $"A file saying it is {format} lays its frames out in {wav.WaveFormat.BlockAlign} "
                + "bytes. Its header does not agree with itself.");
        }

        return format;
    }
}
