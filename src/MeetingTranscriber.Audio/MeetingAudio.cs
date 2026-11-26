using System.Runtime.InteropServices;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

public static class MeetingAudio
{
    public const string FileName = RecordingFiles.Audio;

    public static readonly StreamFormat Interchange = new(
        CapturedAudio.SampleRate,
        CapturedAudio.ChannelCount,
        CapturedAudio.BitsPerSample,
        SampleEncoding.Pcm);

    private const string Unfinished = RecordingFiles.UnfinishedSuffix;

    public static FileInfo In(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return new FileInfo(Path.Combine(folder.FullName, FileName));
    }

    public static Materialised Materialise(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var recording = In(folder);
        var unfinished = new FileInfo(recording.FullName + Unfinished);

        using var loopback = Spool(folder, AudioChannel.Loopback);
        using var microphone = Spool(folder, AudioChannel.Microphone);

        try
        {
            var paused = RecordingPauses.Stretches(folder);
            var (frames, timeline) = Pour(loopback, microphone, unfinished, paused);
            if (frames <= 0)
            {
                throw new AudioCaptureException(
                    paused.Count > 0
                        ? $"'{folder.FullName}' was paused from start to finish, so there is no audio "
                            + "in it to make a recording of."
                        : $"'{folder.FullName}' holds two spools and no audio: neither source delivered a "
                            + "block, so there is no recording in it to make.");
            }

            var peaks = Verify(unfinished, frames);

            File.Move(unfinished.FullName, recording.FullName, overwrite: true);
            recording.Refresh();

            return new Materialised(recording, frames, timeline, peaks);
        }
        catch
        {
            BlockSpool.Erase(unfinished);
            throw;
        }
    }

    private static SpoolReader Spool(DirectoryInfo folder, AudioChannel channel)
    {
        var file = BlockSpool.FileFor(folder, channel);
        var spool = SpoolReader.Open(file);

        try
        {
            if (spool.Channel != channel)
            {
                throw new AudioCaptureException(
                    $"'{file.Name}' says it holds the {spool.Channel} source. A spool carries which "
                    + "source it is, and a recording built on the name instead would put one "
                    + "device's audio on the other one's channel.");
            }

            return spool;
        }
        catch
        {
            spool.Dispose();
            throw;
        }
    }

    private static (long Frames, TimelineSummary Timeline) Pour(
        SpoolReader loopback,
        SpoolReader microphone,
        FileInfo into,
        IReadOnlyList<(long From, long? To)> paused)
    {
        using var wav = new WaveFileWriter(into.FullName, BlockSpool.WaveFormatOf(Interchange));
        var aligned = new AlignedWav(wav);
        var timeline = SharedTimeline.Of(loopback.Format, microphone.Format, aligned, paused);

        foreach (var packet in InOrder(loopback.Packets(), microphone.Packets()))
        {
            timeline.Take(packet);
        }

        var timed = timeline.Close();
        return (aligned.Frames, timed);
    }

    private static IEnumerable<CapturePacket> InOrder(
        IEnumerable<CapturePacket> loopback,
        IEnumerable<CapturePacket> microphone)
    {
        using var others = loopback.GetEnumerator();
        using var mine = microphone.GetEnumerator();
        var hasOthers = others.MoveNext();
        var hasMine = mine.MoveNext();

        var placed = new long[CapturedAudio.ChannelCount];

        long Placing(CapturePacket packet)
        {
            var index = CapturedAudio.IndexOf(packet.Channel);
            if (packet.TimingIsSound)
            {
                placed[index] = packet.CapturedAt.Ticks;
            }

            return placed[index];
        }

        while (hasOthers || hasMine)
        {
            if (hasOthers && (!hasMine || Placing(others.Current) <= Placing(mine.Current)))
            {
                yield return others.Current;
                hasOthers = others.MoveNext();
            }
            else
            {
                yield return mine.Current;
                hasMine = mine.MoveNext();
            }
        }
    }

    private static IReadOnlyList<LevelReading> Verify(FileInfo wav, long frames)
    {
        using var played = new WaveFileReader(wav.FullName);

        var format = StreamFormat.Of(played.WaveFormat);
        if (format != Interchange)
        {
            throw new AudioCaptureException(
                $"The recording came back as {format}, and a recording is {Interchange}.");
        }

        var frameBytes = Interchange.Channels * Interchange.BytesPerSample;
        if (played.Length != frames * frameBytes)
        {
            throw new AudioCaptureException(
                $"The recording says it is {played.Length / frameBytes} frames long and the timeline "
                + $"handed over {frames}. What is on the disk is not the recording that was made.");
        }

        var peaks = new float[CapturedAudio.ChannelCount];
        var block = new byte[frameBytes * 4096];
        var counted = 0L;
        int read;
        while ((read = played.Read(block, 0, block.Length)) > 0)
        {
            counted += read;
            for (var channel = 0; channel < peaks.Length; channel++)
            {
                peaks[channel] = MathF.Max(
                    peaks[channel], Levels.Peak(block.AsSpan(0, read), Interchange, channel).Peak);
            }
        }

        if (counted != frames * frameBytes)
        {
            throw new AudioCaptureException(
                $"The recording says it is {frames} frames long and gives up {counted / frameBytes}. "
                + "What is on the disk is not the recording that was made.");
        }

        return [.. peaks.Select(peak => new LevelReading(peak))];
    }

    private sealed class AlignedWav(WaveFileWriter wav) : IAlignedAudio
    {
        internal long Frames { get; private set; }

        public void Write(ReadOnlySpan<short> frames)
        {
            wav.Write(MemoryMarshal.AsBytes(frames));
            Frames += frames.Length / CapturedAudio.ChannelCount;
        }
    }
}

public sealed record Materialised(
    FileInfo File,
    long Frames,
    TimelineSummary Timeline,
    IReadOnlyList<LevelReading> Peaks)
{
    public Duration Length => Timeline.Length;

    public LevelReading Loudest(AudioChannel channel) => Peaks[CapturedAudio.IndexOf(channel)];
}
