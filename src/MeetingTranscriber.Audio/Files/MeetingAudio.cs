using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;

namespace MeetingTranscriber.Audio.Files;

// The meeting's audio: both spools poured onto the shared timeline into one interleaved stereo
// WAV (channel 0 loopback, channel 1 microphone), with the pauses cut out. It holds nothing the
// spools do not, so it can always be made again and comes out byte for byte the same.
public static class MeetingAudio
{
    public const string FileName = RecordingFiles.Audio;

    public static readonly StreamFormat Interchange = new(
        CapturedAudio.SampleRate,
        CapturedAudio.ChannelCount,
        CapturedAudio.BitsPerSample,
        SampleEncoding.Pcm);

    public static FileInfo In(DirectoryInfo folder) => new(Path.Combine(folder.FullName, FileName));

    // Written under the unfinished suffix and renamed only once read back whole: a half-written
    // audio.wav would be taken for the meeting by everything downstream.
    public static Materialised Materialise(DirectoryInfo folder)
    {
        var recording = In(folder);
        var unfinished = new FileInfo(recording.FullName + RecordingFiles.UnfinishedSuffix);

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

    // The spool's header names its channel; the file name is only where it was looked for.
    private static SpoolReader Spool(DirectoryInfo folder, AudioChannel channel)
    {
        var file = BlockSpool.FileFor(folder, channel);
        var spool = SpoolReader.Open(file);

        if (spool.Channel != channel)
        {
            spool.Dispose();
            throw new AudioCaptureException(
                $"'{file.Name}' says it holds the {spool.Channel} source, and a recording built on the "
                + "name instead would put one device's audio on the other one's channel.");
        }

        return spool;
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

    // Merges the two spools in capture order, as the devices read them live. A packet whose
    // instant the device did not vouch for sorts where its source's last vouched one did.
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

    // Read back off the disk: it has to be as long as the timeline said, and how loud each
    // channel got comes out of the same pass.
    private static IReadOnlyList<LevelReading> Verify(FileInfo wav, long frames)
    {
        using var played = new WaveFileReader(wav.FullName);

        var frameBytes = Interchange.Channels * Interchange.BytesPerSample;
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
