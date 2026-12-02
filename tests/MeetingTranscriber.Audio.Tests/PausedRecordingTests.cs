using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;

namespace MeetingTranscriber.Audio.Tests;

public sealed class PausedRecordingTests : IDisposable
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private const double LongerThanASourceIsGivenUpOn = 35;

    private static readonly UtcTimestamp Noon = UtcTimestamp.From(new DateTimeOffset(2026, 10, 5, 12, 0, 0, TimeSpan.Zero));

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public PausedRecordingTests() => folder.Create();

    [Fact]
    public void A_paused_block_keeps_where_it_belongs_and_loses_what_was_in_it()
    {
        var pause = new RecordingPause();
        var heard = Room(AudioChannel.Microphone);

        pause.Pause(Noon);
        var paused = pause.Reaching(heard);

        paused.Channel.ShouldBe(heard.Channel);
        paused.DevicePosition.ShouldBe(heard.DevicePosition);
        paused.CapturedAt.ShouldBe(heard.CapturedAt);
        paused.TimingIsSound.ShouldBe(heard.TimingIsSound);
        paused.Samples.Length.ShouldBe(heard.Samples.Length);
        paused.Samples.ToArray().ShouldAllBe(sample => sample == 0);

        heard.Samples.ToArray().ShouldAllBe(sample => sample == 0x7f);
    }

    [Fact]
    public void What_the_devices_hear_reaches_the_recording_until_somebody_pauses()
    {
        var pause = new RecordingPause();
        var heard = Room(AudioChannel.Microphone);

        pause.IsPaused.ShouldBeFalse();
        pause.Reaching(heard).ShouldBeSameAs(heard);

        pause.Pause(Noon);
        pause.IsPaused.ShouldBeTrue();
        pause.Reaching(heard).ShouldNotBeSameAs(heard);

        pause.Resume(Noon);
        pause.IsPaused.ShouldBeFalse();
        pause.Reaching(heard).ShouldBeSameAs(heard);
    }

    [Fact]
    public void Both_channels_pause_on_the_one_answer()
    {
        var pause = new RecordingPause();
        var others = Room(AudioChannel.Loopback);
        var me = Room(AudioChannel.Microphone);

        pause.Pause(Noon);

        pause.Reaching(others).Samples.ToArray().ShouldAllBe(sample => sample == 0);
        pause.Reaching(me).Samples.ToArray().ShouldAllBe(sample => sample == 0);
    }

    [Fact]
    public void A_block_larger_than_any_kept_silence_is_silenced_too()
    {
        var big = new byte[256 * 1024];
        Array.Fill(big, (byte)0x7f);

        var pause = new RecordingPause();
        pause.Pause(Noon);

        var paused = pause.Reaching(
            new CapturePacket(AudioChannel.Loopback, 0, MonotonicInstant.FromTicks((long)Math.Round(10_000d * (0))), big));

        paused.Samples.Length.ShouldBe(big.Length);
        paused.Samples.ToArray().ShouldAllBe(sample => sample == 0);
    }

    [Fact]
    public void A_meeting_paused_longer_than_a_source_is_given_up_on_leaves_the_pause_out()
    {
        const double before = 5;
        const double after = 5;
        var whole = before + LongerThanASourceIsGivenUpOn + after;

        Record(whole, pausedFrom: before, pausedUntil: before + LongerThanASourceIsGivenUpOn);

        var recording = MeetingAudio.Materialise(folder);

        recording.Length.Milliseconds.ShouldBeInRange(
            (long)(((before + after) * 1_000) - 100), (long)(((before + after) * 1_000) + 100));

        var frames = Read(recording.File);

        Loudest(frames, from: 1, until: before - 0.5).ShouldBeGreaterThan(Loudness.Loud);
        Loudest(frames, from: before + 0.5, until: before + after - 0.5).ShouldBeGreaterThan(Loudness.Loud);
    }

    [Fact]
    public void What_was_said_after_a_pause_lands_the_pause_earlier()
    {
        const double pausedFrom = 2;
        const double pausedUntil = 5;
        const double spoke = 7;
        const double landsAt = spoke - (pausedUntil - pausedFrom);

        Record(
            seconds: 9,
            pausedFrom,
            pausedUntil,
            room: at => at >= spoke && at < spoke + 0.2 ? 0.9f : 0f);

        var frames = Read(MeetingAudio.Materialise(folder).File);

        Loudest(frames, from: landsAt, until: landsAt + 0.2).ShouldBeGreaterThan(Loudness.Loud);

        Loudest(frames, from: 0, until: landsAt - 0.1).ShouldBe(0f);
        Loudest(frames, from: landsAt + 0.3, until: 5).ShouldBe(0f);
    }

    [Fact]
    public void A_pause_with_no_resume_runs_to_the_end_of_the_recording()
    {
        Record(seconds: 8, pausedFrom: 3, pausedUntil: null);

        var recording = MeetingAudio.Materialise(folder);

        recording.Length.Milliseconds.ShouldBeInRange(2_900, 3_100);
        Loudest(Read(recording.File), from: 0.5, until: 2.5).ShouldBeGreaterThan(Loudness.Loud);
    }

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Record(
        double seconds,
        double pausedFrom,
        double? pausedUntil,
        Func<double, float>? room = null)
    {
        var heard = room ?? Fabricated.Bursts(0.25);
        var pause = new RecordingPause();
        var pressed = false;
        var released = false;

        using var others = Spool(AudioChannel.Loopback, StereoFloat);
        using var mine = Spool(AudioChannel.Microphone, CheapMicrophone);

        foreach (var packet in Fabricated.Merged(
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, seconds, heard),
            Fabricated.Packets(AudioChannel.Microphone, CheapMicrophone, 44_100, 0, seconds, heard)))
        {
            var loopback = packet.Channel is AudioChannel.Loopback;

            var at = packet.DevicePosition
                / (double)(loopback ? StereoFloat.SampleRate : CheapMicrophone.SampleRate);

            if (!pressed && at >= pausedFrom)
            {
                pause.Pause(Noon);
                RecordingPauses.Append(folder, new PauseLine(PauseMark.Paused, packet.CapturedAt.Ticks, Noon));
                pressed = true;
            }

            if (!released && pausedUntil is { } until && at >= until)
            {
                pause.Resume(Noon);
                RecordingPauses.Append(folder, new PauseLine(PauseMark.Resumed, packet.CapturedAt.Ticks, Noon));
                released = true;
            }

            (loopback ? others : mine).Write(pause.Reaching(packet));
        }
    }

    private SpoolWriter Spool(AudioChannel channel, StreamFormat format) =>
        SpoolWriter.Create(BlockSpool.FileFor(folder, channel), channel, format);

    private static CapturePacket Room(AudioChannel channel)
    {
        var heard = new byte[960];
        Array.Fill(heard, (byte)0x7f);

        return new CapturePacket(
            channel,
            DevicePosition: 96_000,
            MonotonicInstant.FromTicks((long)Math.Round(10_000d * (1_234_567))),
            heard,
            TimingIsSound: false);
    }

    private static float Loudest(short[] interleaved, double from, double until)
    {
        var first = (int)(from * CapturedAudio.SampleRate) * CapturedAudio.ChannelCount;
        var last = Math.Min(
            (int)(until * CapturedAudio.SampleRate) * CapturedAudio.ChannelCount, interleaved.Length);

        var peak = 0f;
        for (var at = Math.Max(first, 0); at < last; at++)
        {
            peak = MathF.Max(peak, MathF.Abs(Loudness.Of(interleaved[at])));
        }

        return peak;
    }

    private static short[] Read(FileInfo wav)
    {
        using var played = new WaveFileReader(wav.FullName);
        var bytes = new byte[played.Length];
        played.ReadExactly(bytes);

        return MemoryMarshal.Cast<byte, short>(bytes).ToArray();
    }
}
