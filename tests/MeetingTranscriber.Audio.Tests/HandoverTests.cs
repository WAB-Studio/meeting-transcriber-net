using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public class HandoverTests
{
    private static readonly InvalidOperationException Died = new("the replacement stopped answering");

    [Fact]
    public void An_end_that_arrives_before_the_channel_is_reported_when_it_takes_over()
    {
        var reported = new List<Exception?>();
        var handover = new Handover(reported.Add);

        handover.Ended(Died);

        reported.ShouldBeEmpty();

        handover.TookOver();

        reported.ShouldHaveSingleItem().ShouldBeSameAs(Died);
    }

    [Fact]
    public void An_end_that_arrives_after_the_channel_took_over_is_reported_there_and_then()
    {
        var reported = new List<Exception?>();
        var handover = new Handover(reported.Add);

        handover.TookOver();

        reported.ShouldBeEmpty();

        handover.Ended(Died);

        reported.ShouldHaveSingleItem().ShouldBeSameAs(Died);
    }

    [Fact]
    public void A_move_the_channel_has_already_left_reports_nothing()
    {
        var reported = new List<Exception?>();
        var first = new Handover(reported.Add);

        first.TookOver();

        first.Retire();

        first.Ended(stopped: null);

        reported.ShouldBeEmpty();
    }

    [Fact]
    public void Retiring_a_move_that_took_over_and_then_reported_changes_nothing()
    {
        var reported = new List<Exception?>();
        var handover = new Handover(reported.Add);

        handover.TookOver();
        handover.Ended(Died);
        handover.Retire();

        reported.ShouldHaveSingleItem().ShouldBeSameAs(Died);
    }

    [Fact]
    public void The_end_is_reported_exactly_once()
    {
        var reported = new List<Exception?>();
        var handover = new Handover(reported.Add);

        handover.Ended(Died);
        handover.Ended(new InvalidOperationException("and again"));
        handover.TookOver();
        handover.TookOver();
        handover.Ended(new InvalidOperationException("late"));

        reported.ShouldHaveSingleItem().ShouldBeSameAs(Died);
    }

    [Fact]
    public void An_end_with_no_reason_is_still_reported()
    {
        var reported = new List<Exception?>();
        var handover = new Handover(reported.Add);

        handover.Ended(stopped: null);
        handover.TookOver();

        reported.ShouldHaveSingleItem().ShouldBeNull();
    }

    [Fact]
    public void Racing_the_two_arrivals_still_reports_one_end()
    {
        const int Goes = 5_000;

        var reported = 0;
        Exception? why = null;
        Handover? racing = null;

        var stopping = TestContext.Current.CancellationToken;

        using var line = new Barrier(3);

        var capture = Racing(() => racing!.Ended(Died));
        var moving = Racing(() => racing!.TookOver());

        capture.Start();
        moving.Start();

        for (var go = 0; go < Goes; go++)
        {
            reported = 0;
            why = null;

            racing = new Handover(stopped =>
            {
                Interlocked.Increment(ref reported);
                Interlocked.CompareExchange(ref why, stopped, null);
            });

            line.SignalAndWait(stopping);
            line.SignalAndWait(stopping);

            Volatile.Read(ref reported).ShouldBe(1, $"go {go}");
            Volatile.Read(ref why).ShouldBeSameAs(Died, $"go {go}");
        }

        capture.Join();
        moving.Join();

        Thread Racing(Action arriving) => new(() =>
        {
            for (var go = 0; go < Goes; go++)
            {
                line.SignalAndWait(stopping);
                arriving();
                line.SignalAndWait(stopping);
            }
        });
    }
}
