using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public class SourceMeterTests
{
    [Fact]
    public void A_meter_nothing_reached_is_silent()
    {
        var meter = new SourceMeter();

        meter.Read().IsSilent.ShouldBeTrue();
        meter.Loudest.IsSilent.ShouldBeTrue();
    }

    [Fact]
    public void A_reading_is_the_loudest_block_since_the_previous_one()
    {
        var meter = new SourceMeter();

        meter.Add(new LevelReading(0.2f));
        meter.Add(new LevelReading(0.6f));
        meter.Add(new LevelReading(0.1f));

        meter.Read().Peak.ShouldBe(0.6f);
    }

    [Fact]
    public void Reading_it_starts_the_next_stretch()
    {
        var meter = new SourceMeter();
        meter.Add(new LevelReading(0.6f));
        meter.Read();

        meter.Read().IsSilent.ShouldBeTrue();
    }

    [Fact]
    public void The_loudest_it_has_been_survives_being_read()
    {
        var meter = new SourceMeter();
        meter.Add(new LevelReading(0.6f));
        meter.Read();
        meter.Add(new LevelReading(0.1f));

        meter.Loudest.Peak.ShouldBe(0.6f);
        meter.Read().Peak.ShouldBe(0.1f);
        meter.Loudest.Peak.ShouldBe(0.6f);
    }
}
