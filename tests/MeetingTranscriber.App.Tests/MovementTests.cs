using MeetingTranscriber.App.Helpers;

namespace MeetingTranscriber.App.Tests;

public class MovementTests
{
    public static TheoryData<Move> EveryMove() => [.. Enum.GetValues<Move>()];

    [Theory]
    [MemberData(nameof(EveryMove))]
    public void Every_move_takes_no_time_at_all_when_the_platform_asks_for_none(Move move)
    {
        Asked(false).Milliseconds(move).ShouldBe(0);
    }

    [Theory]
    [MemberData(nameof(EveryMove))]
    public void Every_move_takes_time_when_the_platform_allows_it(Move move)
    {
        Asked(true).Milliseconds(move).ShouldBeGreaterThan(0);
    }

    [Theory]
    [MemberData(nameof(EveryMove))]
    public void What_a_move_is_worth_depends_on_nothing_but_the_platform(Move move)
    {
        Asked(true).Milliseconds(move).ShouldNotBe(Asked(false).Milliseconds(move));
    }

    private static Movement Asked(bool allowed) => new(ThePlatformAllowsAnimation: allowed);

    [Fact]
    public void The_three_lengths_are_the_ones_the_design_names()
    {
        Asked(true).Milliseconds(Move.AnsweringAPress).ShouldBe(150);
        Asked(true).Milliseconds(Move.EnteringOrLeaving).ShouldBe(250);
        Asked(true).Milliseconds(Move.Travelling).ShouldBe(300);
    }

    [Fact]
    public void A_move_that_is_not_one_of_the_four_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => Asked(true).Milliseconds((Move)(-1)));
    }
}
