using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public class SharedTimelineTests
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat MonoFloat = new(48_000, 1, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    [Fact]
    public void Two_fabricated_sources_come_out_as_one_pair_of_channels()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 5, Fabricated.Bursts(1)),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 5, Fabricated.Bursts(1, lengthMs: 20)));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(4_940, 5_060);
        collected.Frames.ShouldBeInRange((5 * CapturedAudio.SampleRate) - 1_000, (5 * CapturedAudio.SampleRate) + 1_000);
        collected.Loudest(AudioChannel.Loopback, 2, 2.1).ShouldBeGreaterThan(0.5f);
        collected.Loudest(AudioChannel.Microphone, 2, 2.1).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void A_stretch_left_out_is_cut_from_both_channels_at_the_same_frames()
    {
        Func<double, float> marks = at => at is >= 1.5 and < 1.6 or >= 3 and < 3.1 ? 0.9f : 0f;
        var loopback = Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 5, marks).ToArray();
        var microphone = Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 5, marks).ToArray();

        long At(double seconds) => loopback[0].CapturedAt.Ticks + (long)(seconds * MonotonicInstant.TicksPerSecond);

        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected, [(At(1), At(2))]);

        Feed(timeline, loopback, microphone);

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(3_940, 4_060);
        collected.Frames.ShouldBeInRange((4 * CapturedAudio.SampleRate) - 1_000, (4 * CapturedAudio.SampleRate) + 1_000);
        foreach (var channel in new[] { AudioChannel.Loopback, AudioChannel.Microphone })
        {
            collected.Loudest(channel, 1.0, 1.9).ShouldBe(0f);
            collected.Loudest(channel, 2.0, 2.1).ShouldBeGreaterThan(0.5f);
            collected.Loudest(channel, 2.2, 3.9).ShouldBe(0f);
        }
    }

    [Fact]
    public void A_source_that_opened_later_starts_later_on_the_timeline()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 3, Fabricated.Bursts(1)),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0.1, 3, _ => 0.9f));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Waited.Milliseconds.ShouldBeInRange(97, 103);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Waited.Milliseconds.ShouldBe(0);
        collected.Loudest(AudioChannel.Microphone, 0, 0.09).ShouldBe(0);
        collected.Loudest(AudioChannel.Microphone, 0.15, 0.2).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void A_packet_after_a_gap_lands_where_its_position_says()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(
                AudioChannel.Loopback,
                StereoFloat,
                48_000,
                0,
                3,
                Fabricated.Bursts(1),
                delivers: Dropping(fromSeconds: 0.3, toSeconds: 0.8)),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 3, Fabricated.Quiet));

        timeline.Close();

        collected.OnsetAfter(AudioChannel.Loopback, 0.9).ShouldNotBeNull().ShouldBe(1.0, tolerance: 0.01);
        collected.OnsetAfter(AudioChannel.Loopback, 1.9).ShouldNotBeNull().ShouldBe(2.0, tolerance: 0.01);
    }

    [Fact]
    public void A_stretch_the_device_never_delivered_stays_a_gap_of_its_own_length()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(
                AudioChannel.Loopback,
                StereoFloat,
                48_000,
                0,
                3,
                _ => 0.9f,
                delivers: Dropping(fromSeconds: 0.3, toSeconds: 0.8)),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 3, Fabricated.Quiet));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing.Milliseconds.ShouldBeInRange(480, 520);
        summary.Length.Milliseconds.ShouldBeInRange(2_940, 3_060);
        collected.Loudest(AudioChannel.Loopback, 0.35, 0.75).ShouldBe(0);
        collected.Loudest(AudioChannel.Loopback, 0.9, 1.0).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void Sources_that_agree_on_nothing_come_out_at_one_rate_and_one_width()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, CheapMicrophone, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 4, Fabricated.Bursts(1)),
            Fabricated.Packets(AudioChannel.Microphone, CheapMicrophone, 44_100, 0, 4, Fabricated.Bursts(1), packetFrames: 441));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(3_940, 4_060);
        collected.OnsetAfter(AudioChannel.Loopback, 2.9).ShouldNotBeNull().ShouldBe(3.0, tolerance: 0.01);
        collected.OnsetAfter(AudioChannel.Microphone, 2.9).ShouldNotBeNull().ShouldBe(3.0, tolerance: 0.01);
    }

    [Fact]
    public void A_fast_clock_is_pulled_back_throughout_and_not_at_the_end()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);
        const double Fast = 48_000 * 1.002;

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 60, Fabricated.Bursts(10)),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, Fast, 0, 60, Fabricated.Bursts(10)));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).MeasuredRate.ShouldBe(Fast, tolerance: 20);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).MeasuredRate.ShouldBe(48_000, tolerance: 20);

        for (var marker = 10; marker <= 50; marker += 10)
        {
            var loopback = collected.OnsetAfter(AudioChannel.Loopback, marker - 1).ShouldNotBeNull();
            var microphone = collected.OnsetAfter(AudioChannel.Microphone, marker - 1).ShouldNotBeNull();

            loopback.ShouldBe(marker, tolerance: 0.004);
            microphone.ShouldBe(marker, tolerance: 0.004);
        }
    }

    [Fact]
    public void A_source_whose_position_goes_backwards_keeps_the_meeting_and_stops_trusting_its_counter()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());
        var packets = Fabricated
            .Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet)
            .Take(5)
            .ToList();

        foreach (var packet in packets.Take(4))
        {
            timeline.Take(packet);
        }

        timeline.Take(packets[4] with { DevicePosition = packets[1].DevicePosition });

        var summary = timeline.Close().Sources.Single(source => source.Channel == AudioChannel.Loopback);

        summary.CounterUndecided.ShouldBeTrue();
        summary.CounterGivenUp.ShouldBeFalse();
    }

    [Fact]
    public void A_microphone_that_numbers_its_frames_at_its_own_rate_still_records_the_meeting()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 8, Fabricated.Bursts(1)),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, 48_000, 0, 8, Fabricated.Bursts(1), countsAtRate: 16_000));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(7_900, 8_100);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeLessThan(100);

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeFalse();

        foreach (var second in new[] { 1, 3, 6 })
        {
            collected.Loudest(AudioChannel.Microphone, second, second + 0.1).ShouldBeGreaterThan(0.5f);
            collected.Loudest(AudioChannel.Microphone, second + 0.3, second + 0.9).ShouldBe(0);
        }
    }

    [Fact]
    public void A_webcam_whose_first_packet_is_short_is_still_read_in_its_own_rate()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        var microphone = Fabricated
            .Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 8, Fabricated.Bursts(1), countsAtRate: 16_000)
            .ToList();

        microphone[0] = microphone[0] with { Samples = microphone[0].Samples[..(463 * 4)] };

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 8, Fabricated.Bursts(1)),
            microphone);

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeFalse();

        foreach (var second in new[] { 1, 3, 6 })
        {
            collected.Loudest(AudioChannel.Microphone, second, second + 0.1).ShouldBeGreaterThan(0.5f);
        }
    }

    [Fact]
    public void A_counter_whose_unit_does_not_divide_the_packets_evenly_is_still_read_in_its_own_rate()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 30, Fabricated.Quiet),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, 48_000, 0, 30, Fabricated.Quiet, countsAtRate: 11_025));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeFalse();
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeLessThan(100);
        summary.Length.Milliseconds.ShouldBeInRange(29_900, 30_100);
    }

    [Fact]
    public void A_counter_that_reads_low_once_and_then_counts_in_the_frames_it_hands_over_is_given_up_and_the_meeting_kept()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        var microphone = Fabricated
            .Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 8, Fabricated.Quiet)
            .ToList();

        microphone[1] = microphone[1] with { DevicePosition = microphone[0].DevicePosition + 160 };

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 8, Fabricated.Quiet),
            microphone);

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeTrue();
        summary.Length.Milliseconds.ShouldBeInRange(7_900, 8_100);
    }

    [Fact]
    public void A_counter_no_rate_of_its_own_explains_is_still_given_up_on()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 8, Fabricated.Quiet),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, 48_000, 0, 8, Fabricated.Quiet, countsAtRate: 10_000));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeTrue();
        summary.Length.Milliseconds.ShouldBeInRange(7_900, 8_100);
    }

    [Fact]
    public void A_counter_read_in_its_own_rate_that_falls_behind_is_given_up_on()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        var microphone = Fabricated
            .Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 8, Fabricated.Quiet, countsAtRate: 16_000)
            .ToList();

        microphone[300] = microphone[300] with { DevicePosition = microphone[299].DevicePosition };

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 8, Fabricated.Quiet),
            microphone);

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeTrue();
        summary.Length.Milliseconds.ShouldBeInRange(7_900, 8_100);
    }

    [Fact]
    public void A_source_that_ends_before_its_counter_is_explained_says_it_was_never_read()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 0.5, Fabricated.Quiet),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, 48_000, 0, 0.5, Fabricated.Quiet, countsAtRate: 16_000));

        var summary = timeline.Close().Sources.Single(source => source.Channel == AudioChannel.Microphone);

        summary.CounterUndecided.ShouldBeTrue();
        summary.CounterGivenUp.ShouldBeFalse();
    }

    [Fact]
    public void A_source_that_lost_a_stretch_before_its_counter_was_read_still_records_the_meeting()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        var microphone = Fabricated
            .Packets(
                AudioChannel.Microphone, MonoFloat, realRate: 48_096, 0, 6, Fabricated.Quiet,
                delivers: Dropping(1, 2))
            .ToList();

        microphone[^1] = microphone[^1] with { DevicePosition = microphone[^2].DevicePosition };

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 6, Fabricated.Quiet),
            microphone);

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterUndecided.ShouldBeTrue();
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeFalse();
        summary.Length.Milliseconds.ShouldBeInRange(5_900, 6_100);
    }

    [Fact]
    public void A_recording_says_which_of_its_sources_had_its_counter_given_up_on()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 8, Fabricated.Quiet),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, 48_000, 0, 8, Fabricated.Quiet, countsAtRate: 10_000));

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).CounterGivenUp.ShouldBeTrue();

        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).CounterGivenUp.ShouldBeFalse();
    }

    [Fact]
    public void A_closed_timeline_takes_nothing_more_and_does_not_close_twice()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());
        var packet = Fabricated
            .Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet)
            .First();

        timeline.Take(packet);
        timeline.Close();

        Should.Throw<AudioCaptureException>(() => timeline.Take(packet));
        Should.Throw<AudioCaptureException>(() => timeline.Close());
    }

    [Fact]
    public void The_last_of_the_recording_is_not_left_inside_the_resampler()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, _ => 0.9f),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 1, Fabricated.Quiet));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(999, 1_001);
        collected.Loudest(AudioChannel.Loopback, 0.99, 1.0).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void A_source_that_goes_quiet_does_not_hold_the_rest_of_the_meeting()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 45, _ => 0.9f),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 2, _ => 0.9f));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(44_900, 45_100);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeInRange(42_900, 43_100);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing.Milliseconds.ShouldBe(0);
        collected.Loudest(AudioChannel.Microphone, 1, 2).ShouldBeGreaterThan(0.5f);
        collected.Loudest(AudioChannel.Microphone, 40, 44).ShouldBe(0);
        collected.Loudest(AudioChannel.Loopback, 40, 44).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void A_source_the_recording_left_behind_is_refused_rather_than_inserted()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 40, Fabricated.Quiet),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 2, Fabricated.Quiet));

        var late = Fabricated
            .Packets(AudioChannel.Microphone, MonoFloat, 48_000, 39, 40, Fabricated.Quiet)
            .First();

        Should.Throw<AudioCaptureException>(() => timeline.Take(late))
            .Message.ShouldContain("went quiet");
    }

    [Fact]
    public void A_source_that_stopped_early_does_not_cut_the_meeting_short()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 20, Fabricated.Bursts(1)),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 15, Fabricated.Bursts(1)));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(19_940, 20_060);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Missing.Milliseconds.ShouldBeInRange(4_940, 5_060);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing.Milliseconds.ShouldBe(0);

        collected.OnsetAfter(AudioChannel.Microphone, 13.9).ShouldNotBeNull().ShouldBe(14, tolerance: 0.005);
        collected.Loudest(AudioChannel.Microphone, 14.5, 20).ShouldBe(0);
        collected.OnsetAfter(AudioChannel.Loopback, 18.9).ShouldNotBeNull().ShouldBe(19, tolerance: 0.005);
    }

    [Fact]
    public void Handing_a_source_over_in_clumps_seconds_late_records_the_same_meeting()
    {
        LongestRun(Delivery(clumpedIntoSeconds: 0)).ShouldBeLessThan(10);
        LongestRun(Delivery(clumpedIntoSeconds: 5)).ShouldBeGreaterThan(100);

        var smooth = Record(clumpedIntoSeconds: 0);
        var jittery = Record(clumpedIntoSeconds: 5);

        jittery.Recording.Frames.ShouldBe(smooth.Recording.Frames);
        jittery.Recording.FirstDifferenceFrom(smooth.Recording).ShouldBeNull();
        jittery.Summary.Length.ShouldBe(smooth.Summary.Length);
        jittery.Summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Waited
            .ShouldBe(smooth.Summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Waited);
    }

    [Fact]
    public void Handing_a_source_over_later_than_the_timeline_waits_gives_that_source_up()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        var refused = Should.Throw<AudioCaptureException>(() =>
        {
            foreach (var packet in Fabricated.Merged(
                Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 60, Fabricated.Quiet),
                Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 60, Fabricated.Quiet),
                clumpedIntoSeconds: 35))
            {
                timeline.Take(packet);
            }
        });

        refused.Message.ShouldContain("went quiet");
    }

    private static IEnumerable<CapturePacket> Delivery(double clumpedIntoSeconds) =>
        Fabricated.Merged(
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 60, Fabricated.Bursts(1)),
            Fabricated.Packets(
                AudioChannel.Microphone, CheapMicrophone, 44_100, 0.04, 60, Fabricated.Bursts(1), packetFrames: 441),
            clumpedIntoSeconds);

    private static int LongestRun(IEnumerable<CapturePacket> delivery)
    {
        var longest = 0;
        var run = 0;
        AudioChannel? last = null;

        foreach (var packet in delivery)
        {
            run = packet.Channel == last ? run + 1 : 1;
            last = packet.Channel;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    private static (Collected Recording, TimelineSummary Summary) Record(double clumpedIntoSeconds)
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, CheapMicrophone, collected);

        foreach (var packet in Delivery(clumpedIntoSeconds))
        {
            timeline.Take(packet);
        }

        return (collected, timeline.Close());
    }

    [Fact]
    public void A_source_whose_clock_goes_backwards_stops_the_recording()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());
        var packets = Fabricated
            .Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet)
            .Take(3)
            .ToList();

        timeline.Take(packets[0]);
        timeline.Take(packets[2]);

        var backwards = packets[2] with
        {
            DevicePosition = packets[2].DevicePosition + 480,
            CapturedAt = packets[1].CapturedAt,
        };

        Should.Throw<AudioCaptureException>(() => timeline.Take(backwards))
            .Message.ShouldContain("does not go back");
    }

    [Fact]
    public void A_device_whose_two_counters_disagree_stops_the_recording_rather_than_being_clamped()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());

        var half = Should.Throw<AudioCaptureException>(() =>
        {
            foreach (var packet in Fabricated.Packets(
                AudioChannel.Loopback, StereoFloat, realRate: 24_000, 0, 20, Fabricated.Quiet))
            {
                timeline.Take(packet);
            }
        });

        half.Message.ShouldContain("48000 Hz");
    }

    [Fact]
    public void A_packet_the_device_will_not_vouch_for_keeps_its_audio_and_loses_its_measurement()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        Feed(
            timeline,
            Fabricated
                .Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 3, _ => 0.9f)
                .Select(packet => packet.DevicePosition == 48_000 ? packet with { TimingIsSound = false } : packet),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 3, Fabricated.Quiet));

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(2_940, 3_060);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Missing.Milliseconds.ShouldBe(0);
        collected.Loudest(AudioChannel.Loopback, 1, 1.05).ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void A_source_that_opens_with_numbers_its_device_disowns_is_refused()
    {
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, new Collected());
        var first = Fabricated
            .Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet)
            .First() with
        { TimingIsSound = false };

        Should.Throw<AudioCaptureException>(() => timeline.Take(first))
            .Message.ShouldContain("vouch");
    }

    [Fact]
    public void A_width_this_build_cannot_read_is_refused_before_a_packet_can_arrive()
    {
        var twentyFourBit = new StreamFormat(48_000, 2, 24, SampleEncoding.Pcm);

        Should.Throw<AudioCaptureException>(
                () => SharedTimeline.Of(StereoFloat, twentyFourBit, new Collected()))
            .Message.ShouldContain("24 bit");
    }

    [Fact]
    public void A_second_caller_is_refused_rather_than_quietly_serialised()
    {
        var reentrant = new Reentrant();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, reentrant);
        reentrant.Timeline = timeline;

        Feed(
            timeline,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet),
            Fabricated.Packets(AudioChannel.Microphone, MonoFloat, 48_000, 0, 1, Fabricated.Quiet));

        reentrant.Caught.ShouldNotBeNull()
            .ShouldBeOfType<AudioCaptureException>()
            .Message.ShouldContain("at once");
    }

    private sealed class Reentrant : IAlignedAudio
    {
        internal SharedTimeline? Timeline { get; set; }

        internal Exception? Caught { get; private set; }

        public void Write(ReadOnlySpan<short> frames)
        {
            try
            {
                Timeline?.Close();
            }
            catch (AudioCaptureException refused)
            {
                Caught ??= refused;
            }
        }
    }

    [Fact]
    public void A_source_that_never_said_anything_is_silence_rather_than_a_shorter_meeting()
    {
        var collected = new Collected();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, collected);

        foreach (var packet in Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 2, _ => 0.9f))
        {
            timeline.Take(packet);
        }

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange(1_940, 2_060);
        collected.Loudest(AudioChannel.Microphone, 0, 2).ShouldBe(0);
        collected.Loudest(AudioChannel.Loopback, 1, 2).ShouldBeGreaterThan(0.5f);
    }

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

    private static Func<long, bool> Dropping(double fromSeconds, double toSeconds) =>
        position => position < fromSeconds * 48_000 || position >= toSeconds * 48_000;
}
