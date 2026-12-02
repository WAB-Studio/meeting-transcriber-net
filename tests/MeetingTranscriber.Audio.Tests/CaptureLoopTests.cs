using System.Diagnostics;

using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public class CaptureLoopTests
{
    [Fact]
    public void A_loop_that_stops_when_it_is_asked_is_waited_for()
    {
        using var draining = new ManualResetEventSlim(initialState: false);
        var loop = CaptureLoop.Start("stops when asked", running =>
        {
            running.Underway();

            while (running.Running)
            {
                draining.Set();
                Thread.Sleep(1);
            }
        });

        draining.Wait(Deadlines.Patience, TestContext.Current.CancellationToken).ShouldBeTrue();

        var waited = Deadlines.Time(loop.Dispose);

        loop.Abandoned.ShouldBeFalse();
        loop.Running.ShouldBeFalse();
        waited.ShouldNotHaveSpentTheDeadline();
    }

    [Fact]
    public void A_loop_that_will_not_come_back_is_given_up_on_rather_than_waited_on()
    {
        using var stuck = new ManualResetEventSlim(initialState: false);
        var cameBack = false;

        var loop = CaptureLoop.Start("will not come back", running =>
        {
            running.Underway();

            stuck.Wait(Timeout.Infinite);
            cameBack = true;
        });

        try
        {
            var waited = Deadlines.Time(loop.Dispose);

            waited.ShouldHaveWaitedTheDeadline();
            loop.Abandoned.ShouldBeTrue();

            cameBack.ShouldBeFalse();

            Deadlines.Time(loop.Dispose).ShouldNotHaveSpentTheDeadline();
            loop.Abandoned.ShouldBeTrue();
        }
        finally
        {
            stuck.Set();
        }
    }

    [Fact]
    public void A_loop_that_never_gets_underway_is_given_up_on_rather_than_waited_on()
    {
        using var stuck = new ManualResetEventSlim(initialState: false);
        var underway = false;

        try
        {
            var clock = Stopwatch.StartNew();
            var loop = CaptureLoop.Start("will not start", running =>
            {
                stuck.Wait(Timeout.Infinite);
                running.Underway();
                underway = true;
            });
            var waited = clock.Elapsed;

            waited.ShouldHaveWaitedTheDeadline();
            loop.Abandoned.ShouldBeTrue();

            underway.ShouldBeFalse();
            Deadlines.Time(loop.Dispose).ShouldNotHaveSpentTheDeadline();
            loop.Abandoned.ShouldBeTrue();
        }
        finally
        {
            stuck.Set();
        }
    }

    [Fact]
    public void A_loop_that_says_it_is_underway_is_waited_for_and_no_longer()
    {
        var loop = CaptureLoop.Start("starts", running =>
        {
            running.Underway();

            while (running.Running)
            {
                Thread.Sleep(1);
            }
        });

        try
        {
            loop.Abandoned.ShouldBeFalse();
        }
        finally
        {
            loop.Dispose();
        }
    }

    [Fact]
    public void A_loop_given_up_on_still_runs_its_body_when_the_device_answers_late()
    {
        using var late = new ManualResetEventSlim(initialState: false);
        using var drained = new ManualResetEventSlim(initialState: false);

        var loop = CaptureLoop.Start("starts late", running =>
        {
            late.Wait(Timeout.Infinite);
            running.Underway();

            drained.Set();
        });

        try
        {
            loop.Abandoned.ShouldBeTrue();

            late.Set();

            drained.Wait(Deadlines.Patience, TestContext.Current.CancellationToken).ShouldBeTrue(
                "a device that answers after the deadline runs the rest of its loop, so nothing it "
                + "touches was ever anybody else's to close");
        }
        finally
        {
            late.Set();
            loop.Dispose();
        }
    }
}
