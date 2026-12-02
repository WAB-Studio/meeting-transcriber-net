using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Tests;

public class DeviceChangeTests
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat MonoFloat = new(48_000, 1, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    [Fact]
    public void A_channel_whose_device_changed_records_to_the_end()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(timeline, Machine(0, 20), Unplugged(at: 9, backAt: 12, until: 20));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(19_900, 20_100);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(2);

        collected.OnsetAfter(AudioChannel.Microphone, 4.9).ShouldNotBeNull().ShouldBe(5.0, tolerance: 0.02);
        collected.OnsetAfter(AudioChannel.Microphone, 14.9).ShouldNotBeNull().ShouldBe(15.0, tolerance: 0.02);
    }

    [Fact]
    public void The_replacement_numbering_its_frames_from_zero_is_not_a_source_going_backwards()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        var second = Fabricated.Packets(
            AudioChannel.Microphone, MonoFloat, 48_000, 6, 12, Fabricated.Bursts(1));

        Feed(timeline, Machine(0, 12), First(0, 6).Concat(Fabricated.TakingOver(MonoFloat, second)));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(2);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeFalse(
            "a counter starting again is a different device and not a device numbering its frames "
            + "in a unit of its own, and the two are told apart by the recording saying which "
            + "happened rather than by the timeline guessing");
        collected.OnsetAfter(AudioChannel.Microphone, 7.9).ShouldNotBeNull().ShouldBe(8.0, tolerance: 0.02);
    }

    [Fact]
    public void The_stretch_between_the_two_devices_is_a_gap_of_the_length_it_really_was()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(timeline, Machine(0, 20), Unplugged(at: 9, backAt: 12, until: 20));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeInRange(2_900, 3_100);
        collected.Loudest(AudioChannel.Microphone, 9.2, 11.8).ShouldBe(0);

        collected.Loudest(AudioChannel.Loopback, 10, 10.1).ShouldBeGreaterThan(0.5f);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing.Milliseconds.ShouldBeLessThan(100);
    }

    [Fact]
    public void The_replacement_is_recorded_at_whatever_format_it_hands_over()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Machine(0, 20),
            First(0, 9).Concat(Fabricated.TakingOver(
                CheapMicrophone,
                Fabricated.Packets(
                    AudioChannel.Microphone,
                    CheapMicrophone,
                    44_100,
                    12,
                    20,
                    Fabricated.Bursts(1),
                    packetFrames: 441))));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(19_900, 20_100);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(2);

        collected.OnsetAfter(AudioChannel.Microphone, 14.9).ShouldNotBeNull().ShouldBe(15.0, tolerance: 0.02);
        collected.OnsetAfter(AudioChannel.Microphone, 18.9).ShouldNotBeNull().ShouldBe(19.0, tolerance: 0.02);
    }

    [Fact]
    public void A_device_replaced_after_the_recording_gave_up_on_it_still_reaches_the_meeting()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(timeline, Machine(0, 80), Unplugged(at: 5, backAt: 60, until: 80));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(79_800, 80_200);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(2);

        collected.OnsetAfter(AudioChannel.Microphone, 69.9).ShouldNotBeNull().ShouldBe(70.0, tolerance: 0.1);
        collected.Loudest(AudioChannel.Microphone, 10, 55).ShouldBe(0);
    }

    [Fact]
    public void A_source_that_never_changed_device_is_one_stretch()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Machine(0, 6),
            Fabricated.Packets(
                AudioChannel.Microphone,
                MonoFloat,
                48_000,
                0,
                6,
                Fabricated.Bursts(1),
                delivers: position => position < 2 * 48_000 || position >= 3 * 48_000));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(1);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Stretches.ShouldBe(1);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeInRange(950, 1_050);
    }

    [Fact]
    public void A_replacement_whose_first_blocks_carry_no_sound_instant_still_lands_where_it_belongs()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Machine(0, 20),
            First(0, 9).Concat(Fabricated.Unvouched(
                3,
                Fabricated.TakingOver(
                    MonoFloat,
                    Fabricated.Packets(
                        AudioChannel.Microphone, MonoFloat, 48_000, 12, 20, Fabricated.Bursts(1))))));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(2);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeInRange(2_900, 3_150);
        collected.OnsetAfter(AudioChannel.Microphone, 14.9).ShouldNotBeNull().ShouldBe(15.0, tolerance: 0.02);
        collected.Loudest(AudioChannel.Microphone, 9.2, 11.8).ShouldBe(0);
    }

    [Fact]
    public void A_replacement_after_a_give_up_survives_a_first_block_with_no_sound_instant()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Machine(0, 80),
            First(0, 5).Concat(Fabricated.Unvouched(
                3,
                Fabricated.TakingOver(
                    MonoFloat,
                    Fabricated.Packets(
                        AudioChannel.Microphone, MonoFloat, 48_000, 60, 80, Fabricated.Bursts(1))))));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(79_800, 80_200);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Stretches.ShouldBe(2);
        collected.OnsetAfter(AudioChannel.Microphone, 69.9).ShouldNotBeNull().ShouldBe(70.0, tolerance: 0.1);
    }

    [Fact]
    public void A_replacement_for_a_device_that_never_spoke_lands_where_the_recording_got_to()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Machine(0, 60),
            Fabricated.TakingOver(
                MonoFloat,
                Fabricated.Packets(
                    AudioChannel.Microphone, MonoFloat, 48_000, 40, 60, Fabricated.Bursts(1))));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(59_800, 60_200);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeInRange(39_000, 41_500);
        collected.OnsetAfter(AudioChannel.Microphone, 44.9).ShouldNotBeNull().ShouldBe(45.0, tolerance: 0.1);
        collected.Loudest(AudioChannel.Microphone, 5, 35).ShouldBe(0);
    }

    private static IEnumerable<CapturePacket> Machine(double fromSeconds, double untilSeconds) =>
        Fabricated.Packets(
            AudioChannel.Loopback, StereoFloat, 48_000, fromSeconds, untilSeconds, Fabricated.Bursts(1));

    private static IEnumerable<CapturePacket> First(double fromSeconds, double untilSeconds) =>
        Fabricated.Packets(
            AudioChannel.Microphone, MonoFloat, 48_000, fromSeconds, untilSeconds, Fabricated.Bursts(1));

    private static IEnumerable<CapturePacket> Unplugged(double at, double backAt, double until) =>
        First(0, at).Concat(Fabricated.TakingOver(
            MonoFloat,
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, 48_000, backAt, until, Fabricated.Bursts(1))));

    private static void Feed(
        SharedTimeline timeline,
        IEnumerable<CapturePacket> loopback,
        IEnumerable<CapturePacket> microphone)
    {
        foreach (var packet in Fabricated.Merged(loopback, microphone))
        {
            timeline.Take(packet);
        }
    }
}
