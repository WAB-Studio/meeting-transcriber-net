using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Tests;

public class TimelineDriftTests
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat MonoFloat = new(48_000, 1, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private const double LoopbackCrystal = 48_000 * 0.999_95;

    private const double MicrophoneCrystal = 44_100 * 1.000_2;

    private const double JitterMs = 1;

    [Fact]
    public void Two_hours_of_two_devices_that_disagree_stay_under_fifty_milliseconds_apart()
    {
        const double Hours = 2;
        const double Marker = 60;
        const double Seconds = Hours * 60 * 60;

        var onsets = new Onsets();
        var timeline = SharedTimeline.Of(StereoFloat, CheapMicrophone, onsets);

        foreach (var packet in Fabricated.Merged(
            Fabricated.Packets(
                AudioChannel.Loopback, StereoFloat, LoopbackCrystal, 0, Seconds, Fabricated.Bursts(Marker),
                jitterMs: JitterMs),
            Fabricated.Packets(
                AudioChannel.Microphone, CheapMicrophone, MicrophoneCrystal, 0, Seconds, Fabricated.Bursts(Marker),
                packetFrames: 441, jitterMs: JitterMs)))
        {
            timeline.Take(packet);
        }

        var summary = timeline.Close();

        summary.Length.Milliseconds.ShouldBeInRange((long)((Seconds * 1_000) - 100), (long)(Seconds * 1_000) + 100);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).MeasuredRate.ShouldBe(LoopbackCrystal, tolerance: 1);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).MeasuredRate.ShouldBe(MicrophoneCrystal, tolerance: 1);

        var loopback = onsets.On(AudioChannel.Loopback);
        var microphone = onsets.On(AudioChannel.Microphone);
        var expected = (int)(Seconds / Marker);

        loopback.Count.ShouldBe(expected);
        microphone.Count.ShouldBe(expected);

        for (var marker = 0; marker < expected; marker++)
        {
            Math.Abs(loopback[marker] - microphone[marker])
                .ShouldBeLessThan(0.050, $"marker {marker} at {marker * Marker} s");
            loopback[marker].ShouldBe(marker * Marker, tolerance: 0.050);
            microphone[marker].ShouldBe(marker * Marker, tolerance: 0.050);
        }
    }

    [Fact]
    public void Two_hours_of_a_microphone_counting_in_a_rate_of_its_own_and_running_slow_stay_under_fifty_milliseconds_apart()
    {
        const double Marker = 60;
        const double Seconds = 2 * 60 * 60;
        const double Slow = 48_000 * 0.999_8;

        var onsets = new Onsets();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, onsets);

        foreach (var packet in Fabricated.Merged(
            Fabricated.Packets(
                AudioChannel.Loopback, StereoFloat, LoopbackCrystal, 0, Seconds, Fabricated.Bursts(Marker),
                jitterMs: JitterMs),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, Slow, 0, Seconds, Fabricated.Bursts(Marker),
                jitterMs: JitterMs, countsAtRate: 16_000)))
        {
            timeline.Take(packet);
        }

        var summary = timeline.Close();
        var microphoneSummary = summary.Sources.Single(source => source.Channel == AudioChannel.Microphone);

        microphoneSummary.CounterGivenUp.ShouldBeFalse();
        microphoneSummary.MeasuredRate.ShouldBe(Slow, tolerance: 1);
        microphoneSummary.Missing.Milliseconds.ShouldBeLessThan(100);

        var loopback = onsets.On(AudioChannel.Loopback);
        var microphone = onsets.On(AudioChannel.Microphone);
        var expected = (int)(Seconds / Marker);

        loopback.Count.ShouldBe(expected);
        microphone.Count.ShouldBe(expected);

        for (var marker = 0; marker < expected; marker++)
        {
            Math.Abs(loopback[marker] - microphone[marker])
                .ShouldBeLessThan(0.050, $"marker {marker} at {marker * Marker} s");
            loopback[marker].ShouldBe(marker * Marker, tolerance: 0.050);
            microphone[marker].ShouldBe(marker * Marker, tolerance: 0.050);
        }
    }

    [Fact]
    public void A_source_that_opened_late_and_runs_fast_reports_the_wait_apart_from_the_rate()
    {
        const double Fast = 48_000 * 1.002;
        const double Late = 0.25;

        var onsets = new Onsets();
        var timeline = SharedTimeline.Of(StereoFloat, MonoFloat, onsets);

        foreach (var packet in Fabricated.Merged(
            Fabricated.Packets(
                AudioChannel.Loopback, StereoFloat, 48_000, 0, 60, Fabricated.Bursts(10), jitterMs: JitterMs),
            Fabricated.Packets(
                AudioChannel.Microphone, MonoFloat, Fast, Late, 60, Fabricated.Bursts(10), jitterMs: JitterMs)))
        {
            timeline.Take(packet);
        }

        var summary = timeline.Close();

        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).Waited.Milliseconds.ShouldBeInRange(246, 254);
        summary.Sources.Single(source => source.Channel == AudioChannel.Microphone).MeasuredRate.ShouldBe(Fast, tolerance: 20);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).Waited.Milliseconds.ShouldBe(0);
        summary.Sources.Single(source => source.Channel == AudioChannel.Loopback).MeasuredRate.ShouldBe(48_000, tolerance: 20);

        var loopback = onsets.On(AudioChannel.Loopback);
        var microphone = onsets.On(AudioChannel.Microphone);

        loopback.Count.ShouldBe(6);
        microphone.Count.ShouldBe(5);

        for (var marker = 0; marker < microphone.Count; marker++)
        {
            microphone[marker].ShouldBe((marker + 1) * 10, tolerance: 0.005);
            loopback[marker + 1].ShouldBe((marker + 1) * 10, tolerance: 0.005);
        }
    }
}
