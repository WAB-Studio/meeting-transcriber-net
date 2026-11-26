using MeetingTranscriber.Audio.Timeline;

namespace MeetingTranscriber.Audio.Tests;

public class FramePositionsTests
{
    private const int Rate = 48_000;
    private const int Packet = 480;

    [Fact]
    public void The_first_packet_starts_the_recording_at_nothing()
    {
        var positions = new FramePositions(Rate);

        positions.For(At(1_234.5), timingIsSound: true, Packet).ShouldBe(0);
    }

    [Fact]
    public void A_packet_lands_where_the_instant_the_device_read_it_says()
    {
        var positions = new FramePositions(Rate);
        positions.For(At(100), timingIsSound: true, Packet);

        positions.For(At(150), timingIsSound: true, Packet).ShouldBe(50 * Rate / 1000);
    }

    [Fact]
    public void Jitter_never_puts_a_packet_back_over_the_one_before_it()
    {
        var positions = new FramePositions(Rate);
        positions.For(At(100), timingIsSound: true, Packet);

        positions.For(At(104), timingIsSound: true, Packet).ShouldBe(Packet);
    }

    [Fact]
    public void A_stretch_the_device_never_delivered_stays_the_gap_it_was()
    {
        var positions = new FramePositions(Rate);
        positions.For(At(100), timingIsSound: true, Packet);
        positions.For(At(110), timingIsSound: true, Packet);

        positions.For(At(1_110), timingIsSound: true, Packet).ShouldBe(1_010 * Rate / 1000);
    }

    [Fact]
    public void A_packet_whose_instant_the_device_will_not_vouch_for_goes_straight_after_the_last()
    {
        var positions = new FramePositions(Rate);
        positions.For(At(100), timingIsSound: true, Packet);

        positions.For(At(999_999), timingIsSound: false, Packet).ShouldBe(Packet);
    }

    [Fact]
    public void The_packet_after_an_unvouched_one_is_placed_by_its_instant_again()
    {
        var positions = new FramePositions(Rate);
        positions.For(At(100), timingIsSound: true, Packet);
        positions.For(At(999_999), timingIsSound: false, Packet);

        positions.For(At(300), timingIsSound: true, Packet).ShouldBe(200 * Rate / 1000);
    }

    [Fact]
    public void A_stream_that_opens_with_an_unvouched_instant_is_not_anchored_to_it()
    {
        var positions = new FramePositions(Rate);

        positions.For(At(999_999), timingIsSound: false, Packet).ShouldBe(0);
        positions.For(At(100), timingIsSound: true, Packet).ShouldBe(Packet);
        positions.For(At(110), timingIsSound: true, Packet).ShouldBe(Packet + (10 * Rate / 1000));
    }

    [Fact]
    public void Asking_where_a_packet_goes_moves_the_sequence_past_it()
    {
        var positions = new FramePositions(Rate);
        positions.For(At(100), timingIsSound: true, Packet);

        positions.For(At(100), timingIsSound: true, Packet).ShouldBe(Packet);

        positions.For(At(110), timingIsSound: true, Packet).ShouldBe(2 * Packet);
    }

    [Fact]
    public void Two_callers_at_once_still_get_one_sequence()
    {
        const int each = 2_000;
        var positions = new FramePositions(Rate);
        var placed = new System.Collections.Concurrent.ConcurrentBag<long>();

        Parallel.For(0, 2, thread =>
        {
            for (var packet = 0; packet < each; packet++)
            {
                placed.Add(positions.For(At(100 + (packet * 10)), timingIsSound: true, Packet));
            }
        });

        var order = placed.Order().ToArray();
        order.Length.ShouldBe(2 * each);
        order.Distinct().Count().ShouldBe(order.Length);

        for (var index = 1; index < order.Length; index++)
        {
            (order[index] - order[index - 1]).ShouldBeGreaterThanOrEqualTo(
                Packet, $"packet {index} lands over the one before it");
        }
    }

    [Fact]
    public void A_source_arriving_at_no_rate_at_all_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new FramePositions(0));
    }

    private static MonotonicInstant At(double milliseconds) => MonotonicInstant.FromTicks((long)Math.Round(10_000d * (milliseconds)));
}
