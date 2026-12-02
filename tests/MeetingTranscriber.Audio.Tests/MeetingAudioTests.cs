using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public sealed class MeetingAudioTests : IDisposable
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private const double LongEnoughToBeGivenUp = 35;

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public MeetingAudioTests() => folder.Create();

    [Fact]
    public void Two_spools_become_one_recording_of_the_interchange_format()
    {
        Record(Fabricated.Bursts(0.5), Fabricated.Bursts(0.5), seconds: 3);

        var recording = MeetingAudio.Materialise(folder);

        recording.File.Name.ShouldBe("audio.wav");
        recording.Timeline.Sources.Count.ShouldBe(CapturedAudio.ChannelCount);
        recording.Length.Milliseconds.ShouldBeInRange(2_950, 3_050);

        using var played = new WaveFileReader(recording.File.FullName);
        StreamFormat.Of(played.WaveFormat).ShouldBe(MeetingAudio.Interchange);
        played.Length.ShouldBe(recording.Frames * CapturedAudio.ChannelCount * sizeof(short));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_recording_never_carries_the_microphone_on_channel_0(bool loopbackSpeaks)
    {
        Record(
            loopbackSpeaks ? Fabricated.Bursts(0.25) : Fabricated.Quiet,
            loopbackSpeaks ? Fabricated.Quiet : Fabricated.Bursts(0.25),
            seconds: 2);

        var recording = MeetingAudio.Materialise(folder);

        recording.Loudest(AudioChannel.Loopback).IsSilent.ShouldBe(!loopbackSpeaks);
        recording.Loudest(AudioChannel.Microphone).IsSilent.ShouldBe(loopbackSpeaks);

        var frames = Read(recording.File);
        if (loopbackSpeaks)
        {
            Peak(frames, position: 0).ShouldBeGreaterThan(Loudness.Loud);
            Peak(frames, position: 1).ShouldBe(0f);
        }
        else
        {
            Peak(frames, position: 0).ShouldBe(0f);
            Peak(frames, position: 1).ShouldBeGreaterThan(Loudness.Loud);
        }
    }

    [Fact]
    public void Finishing_the_same_recording_twice_produces_the_same_file()
    {
        Record(Fabricated.Bursts(0.5), Fabricated.Bursts(0.3), seconds: 4);

        var first = MeetingAudio.Materialise(folder);
        var bytes = File.ReadAllBytes(first.File.FullName);

        var again = MeetingAudio.Materialise(folder);

        again.File.FullName.ShouldBe(first.File.FullName);
        again.Frames.ShouldBe(first.Frames);
        again.Length.ShouldBe(first.Length);
        again.Peaks.ShouldBe(first.Peaks);
        File.ReadAllBytes(again.File.FullName).ShouldBe(bytes);
    }

    [Fact]
    public void A_spool_that_was_cut_off_still_becomes_a_recording_of_what_landed()
    {
        Record(Fabricated.Bursts(0.5), Fabricated.Bursts(0.5), seconds: 3);
        var whole = MeetingAudio.Materialise(folder);

        CutOffMidBlock(AudioChannel.Microphone);
        var recording = MeetingAudio.Materialise(folder);

        recording.Frames.ShouldBe(whole.Frames);
        recording.Timeline.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds
            .ShouldBeGreaterThan(whole.Timeline.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds);
        recording.Timeline.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing.ShouldBe(
            whole.Timeline.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing);
    }

    [Fact]
    public void A_packet_the_device_would_not_vouch_for_does_not_hold_its_source_back()
    {
        var wandered = Materialised(Unvouched(at: 40, aheadSeconds: 3_600));
        var beside = Materialised(Unvouched(at: 40, aheadSeconds: 0));

        wandered.Length.ShouldBe(beside.Length);
        wandered.Bytes.ShouldBe(beside.Bytes);
    }

    [Fact]
    public void A_spool_under_the_other_sources_name_is_refused_rather_than_decoded_as_it()
    {
        Record(Fabricated.Bursts(0.5), Fabricated.Bursts(0.5), seconds: 1);
        Swap();

        Should.Throw<AudioCaptureException>(() => MeetingAudio.Materialise(folder))
            .Message.ShouldContain("says it holds the");

        MeetingAudio.In(folder).Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_that_could_not_be_made_leaves_no_file_pretending_to_be_one()
    {
        Fabricated.Spool(
            folder,
            AudioChannel.Loopback,
            StereoFloat,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet));
        Fabricated.Spool(folder, AudioChannel.Microphone, CheapMicrophone, CountersDisagree());

        Should.Throw<AudioCaptureException>(() => MeetingAudio.Materialise(folder))
            .Message.ShouldContain("44100 Hz");

        MeetingAudio.In(folder).Exists.ShouldBeFalse();
        folder.EnumerateFiles("*.partial").ShouldBeEmpty();
    }

    [Fact]
    public void A_microphone_that_numbers_its_frames_at_its_own_rate_becomes_the_meetings_file()
    {
        Fabricated.Spool(
            folder,
            AudioChannel.Loopback,
            StereoFloat,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 4, Fabricated.Bursts(1)));
        Fabricated.Spool(
            folder,
            AudioChannel.Microphone,
            StereoFloat,
            Fabricated.Packets(
                AudioChannel.Microphone, StereoFloat, 48_000, 0, 4, Fabricated.Bursts(1), countsAtRate: 16_000));

        var recording = MeetingAudio.Materialise(folder);

        recording.File.Name.ShouldBe("audio.wav");
        recording.Length.Milliseconds.ShouldBeInRange(3_900, 4_100);
        recording.Timeline.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeFalse();
        recording.Timeline.Sources.Single(source => source.Channel == AudioChannel.Loopback).CounterGivenUp.ShouldBeFalse();

        Peak(Read(recording.File), CapturedAudio.IndexOf(AudioChannel.Microphone)).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void Two_spools_that_never_delivered_a_block_are_not_a_recording()
    {
        foreach (var channel in new[] { AudioChannel.Loopback, AudioChannel.Microphone })
        {
            using (SpoolWriter.Create(BlockSpool.FileFor(folder, channel), channel, StereoFloat))
            {
            }
        }

        Should.Throw<AudioCaptureException>(() => MeetingAudio.Materialise(folder))
            .Message.ShouldContain("no recording in it to make");

        MeetingAudio.In(folder).Exists.ShouldBeFalse();
    }

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static float Peak(short[] interleaved, int position)
    {
        var peak = 0f;
        for (var at = position; at < interleaved.Length; at += CapturedAudio.ChannelCount)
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

    private static List<CapturePacket> CountersDisagree() =>
    [
        .. Fabricated.Packets(
            AudioChannel.Microphone, CheapMicrophone, realRate: 22_050, 0, 8, Fabricated.Quiet),
    ];

    private static List<CapturePacket> Unvouched(int at, double aheadSeconds)
    {
        var packets = Fabricated
            .Packets(AudioChannel.Microphone, CheapMicrophone, 44_100, 0, LongEnoughToBeGivenUp, Fabricated.Bursts(5))
            .ToList();

        packets[at] = packets[at] with
        {
            CapturedAt = MonotonicInstant.FromTicks(
                packets[at].CapturedAt.Ticks + (long)(aheadSeconds * MonotonicInstant.TicksPerSecond)),
            TimingIsSound = false,
        };

        return packets;
    }

    private (Duration Length, byte[] Bytes) Materialised(IEnumerable<CapturePacket> microphone)
    {
        var into = folder.CreateSubdirectory(Guid.NewGuid().ToString("n"));

        Fabricated.Spool(
            into,
            AudioChannel.Loopback,
            StereoFloat,
            Fabricated.Packets(
                AudioChannel.Loopback, StereoFloat, 48_000, 0, LongEnoughToBeGivenUp, Fabricated.Bursts(5)));
        Fabricated.Spool(into, AudioChannel.Microphone, CheapMicrophone, microphone);

        var recording = MeetingAudio.Materialise(into);
        return (recording.Length, File.ReadAllBytes(recording.File.FullName));
    }

    private void Record(Func<double, float> loopback, Func<double, float> microphone, double seconds)
    {
        Fabricated.Spool(
            folder,
            AudioChannel.Loopback,
            StereoFloat,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, seconds, loopback));
        Fabricated.Spool(
            folder,
            AudioChannel.Microphone,
            CheapMicrophone,
            Fabricated.Packets(AudioChannel.Microphone, CheapMicrophone, 44_100, 0, seconds, microphone));
    }

    private void Swap()
    {
        var aside = Path.Combine(folder.FullName, "aside");
        var loopback = BlockSpool.FileFor(folder, AudioChannel.Loopback).FullName;
        var microphone = BlockSpool.FileFor(folder, AudioChannel.Microphone).FullName;

        File.Move(loopback, aside);
        File.Move(microphone, loopback);
        File.Move(aside, microphone);
    }

    private void CutOffMidBlock(AudioChannel channel)
    {
        var file = BlockSpool.FileFor(folder, channel);
        using var stream = file.Open(FileMode.Open, FileAccess.Write);
        stream.SetLength(file.Length - 32);
    }
}
