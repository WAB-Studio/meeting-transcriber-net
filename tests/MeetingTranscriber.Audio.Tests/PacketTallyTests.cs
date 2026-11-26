using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public class PacketTallyTests
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private const int PacketFrames = 480;

    [Fact]
    public void A_source_that_lost_nothing_covers_what_its_positions_span()
    {
        var tally = Take(Packets());

        tally.Packets.ShouldBe(100);
        tally.Covers.Milliseconds.ShouldBe(1_000);
        tally.Lost.Milliseconds.ShouldBe(0);
        tally.Unvouched.ShouldBe(0);
    }

    [Fact]
    public void The_same_bytes_are_a_hole_or_a_shorter_source_depending_on_the_positions()
    {
        var holed = Take(Packets(delivers: position => position is < 4_800 or >= 9_600));
        var shorter = Take(Packets().Take(90));

        holed.Packets.ShouldBe(90);
        holed.Covers.Milliseconds.ShouldBe(1_000);
        holed.Lost.Milliseconds.ShouldBe(100);

        shorter.Packets.ShouldBe(90);
        shorter.Covers.Milliseconds.ShouldBe(900);
        shorter.Lost.Milliseconds.ShouldBe(0);
    }

    [Fact]
    public void Packets_are_as_far_apart_as_the_device_read_them()
    {
        var steady = Take(Packets());
        var holed = Take(Packets(delivers: position => position is < 4_800 or >= 9_600));

        steady.Closest.Milliseconds.ShouldBe(10);
        steady.Furthest.Milliseconds.ShouldBe(10);

        holed.Closest.Milliseconds.ShouldBe(10);
        holed.Furthest.Milliseconds.ShouldBe(110);
    }

    [Fact]
    public void A_packet_whose_instant_the_device_would_not_vouch_for_still_counts_as_meeting()
    {
        var packets = Packets().Take(3).ToArray();
        var tally = Take([packets[0], packets[1] with { TimingIsSound = false }, packets[2]]);

        tally.Packets.ShouldBe(3);
        tally.Unvouched.ShouldBe(1);
        tally.Lost.Milliseconds.ShouldBe(0);
        tally.Covers.Milliseconds.ShouldBe(30);

        tally.Closest.Milliseconds.ShouldBe(20);
        tally.Furthest.Milliseconds.ShouldBe(20);
    }

    [Fact]
    public void A_source_that_opened_with_an_unvouched_packet_still_covers_it()
    {
        var tally = Take(Packets().Take(3).Select(packet => packet with { TimingIsSound = false }));

        tally.Packets.ShouldBe(3);
        tally.Unvouched.ShouldBe(3);
        tally.Covers.Milliseconds.ShouldBe(30);
        tally.Lost.Milliseconds.ShouldBe(0);
        tally.Closest.Milliseconds.ShouldBe(0);
        tally.Furthest.Milliseconds.ShouldBe(0);
    }

    [Fact]
    public void A_source_numbering_its_frames_at_its_own_rate_covers_the_meeting_and_loses_none_of_it()
    {
        var tally = Take(Fabricated.Packets(
            AudioChannel.Loopback, StereoFloat, 48_000, 0, 1, Fabricated.Quiet, PacketFrames, countsAtRate: 16_000));

        tally.Packets.ShouldBe(100);
        tally.Covers.Milliseconds.ShouldBe(1_000);
        tally.Lost.Milliseconds.ShouldBe(0);
    }

    [Fact]
    public void A_source_that_never_spoke_covers_nothing()
    {
        var tally = new PacketTally(StereoFloat);

        tally.Packets.ShouldBe(0);
        tally.Covers.Milliseconds.ShouldBe(0);
        tally.Lost.Milliseconds.ShouldBe(0);
        tally.Closest.Milliseconds.ShouldBe(0);
        tally.Furthest.Milliseconds.ShouldBe(0);
    }

    [Fact]
    public void A_source_whose_device_changed_keeps_what_the_one_before_it_covered()
    {
        var second = Fabricated.TakingOver(
            CheapMicrophone,
            Fabricated.Packets(
                AudioChannel.Loopback, CheapMicrophone, 44_100, 2, 3, Fabricated.Quiet, 441));

        var tally = Take(Packets().Concat(second));

        tally.Packets.ShouldBe(200);

        tally.Covers.Milliseconds.ShouldBeInRange(2_950, 3_050);
        tally.Lost.Milliseconds.ShouldBeInRange(950, 1_050);
    }

    [Fact]
    public void A_device_replaced_with_no_gap_loses_nothing_to_the_changeover()
    {
        var second = Fabricated.TakingOver(
            CheapMicrophone,
            Fabricated.Packets(
                AudioChannel.Loopback, CheapMicrophone, 44_100, 1, 2, Fabricated.Quiet, 441));

        var tally = Take(Packets().Concat(second));

        tally.Covers.Milliseconds.ShouldBeInRange(1_950, 2_050);
        tally.Lost.Milliseconds.ShouldBeLessThan(50);
    }

    private static IEnumerable<CapturePacket> Packets(Func<long, bool>? delivers = null) =>
        Fabricated.Packets(
            AudioChannel.Loopback,
            StereoFloat,
            48_000,
            0,
            1,
            Fabricated.Quiet,
            PacketFrames,
            delivers);

    private static PacketTally Take(IEnumerable<CapturePacket> packets)
    {
        var tally = new PacketTally(StereoFloat);
        foreach (var packet in packets)
        {
            tally.Add(packet);
        }

        return tally;
    }
}
