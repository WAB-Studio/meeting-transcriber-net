using System.Runtime.InteropServices;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;

namespace MeetingTranscriber.Audio;

public sealed record AudioOnDisk(StreamFormat Format, long Frames)
{
    public Duration Length => Duration.FromSeconds((double)Frames / Format.SampleRate);
}

public static class AudioFiles
{
    public const int OneTrack = 1;

    private const int Batch = 4096;

    public static StreamFormat FormatOf(FileInfo file)
    {
        using var wav = Open(file);
        return Shape(wav, out _);
    }

    public static bool IsOneTrack(StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        return format.Channels == OneTrack;
    }

    public static bool IsWhatThisApplicationRecords(StreamFormat format) =>
        MeetingAudio.Interchange == format;

    public static AudioOnDisk Read(FileInfo file)
    {
        using var wav = Open(file);
        var format = Shape(wav, out var frameBytes);
        return new AudioOnDisk(format, Count(wav, frameBytes));
    }

    public static AudioOnDisk MixDownToOneTrack(FileInfo file, FileInfo into)
    {
        ArgumentNullException.ThrowIfNull(into);

        using var wav = Open(file);
        var source = Shape(wav, out var frameBytes);
        var track = new StreamFormat(
            source.SampleRate, OneTrack, CapturedAudio.BitsPerSample, SampleEncoding.Pcm);

        try
        {
            long frames;
            using (var writer = new WaveFileWriter(into.FullName, BlockSpool.WaveFormatOf(track)))
            {
                frames = Pour(wav, source, frameBytes, writer);
            }

            into.Refresh();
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
        ArgumentNullException.ThrowIfNull(file);

        file.Refresh();
        if (!file.Exists)
        {
            throw new AudioCaptureException($"There is no audio at '{file.FullName}'.");
        }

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

        if (frameBytes <= 0 || frameBytes != wav.WaveFormat.BlockAlign)
        {
            throw new AudioCaptureException(
                $"A file saying it is {format} lays its frames out in {wav.WaveFormat.BlockAlign} "
                + $"bytes rather than {frameBytes}. Its header does not agree with itself.");
        }

        if (format.SampleRate <= 0)
        {
            throw new AudioCaptureException(
                $"A file saying it is {format} runs at no rate at all, so there is no length its "
                + "audio could have.");
        }

        return format;
    }

    private static long Count(WaveFileReader wav, int frameBytes)
    {
        var block = new byte[frameBytes * Batch];
        var bytes = 0L;

        int read;
        while ((read = wav.Read(block, 0, block.Length)) > 0)
        {
            bytes += read;
        }

        return bytes / frameBytes;
    }

    private static long Pour(WaveFileReader wav, StreamFormat source, int frameBytes, WaveFileWriter into)
    {
        var block = new byte[frameBytes * Batch];
        var mono = new float[Batch];
        var pcm = new short[Batch];
        var frames = 0L;

        int read;
        while ((read = wav.Read(block, 0, block.Length)) > 0)
        {
            var whole = read - (read % frameBytes);
            var count = whole / frameBytes;

            if (count > 0)
            {
                Samples.ToMono(block.AsSpan(0, whole), source, mono);
                Samples.ToPcm16(mono.AsSpan(0, count), pcm);
                into.Write(MemoryMarshal.AsBytes(pcm.AsSpan(0, count)));
                frames += count;
            }

            if (whole != read)
            {
                break;
            }
        }

        return frames;
    }
}
