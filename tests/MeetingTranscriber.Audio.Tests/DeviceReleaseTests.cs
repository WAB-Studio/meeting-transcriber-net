using System.Runtime.InteropServices;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Tests;

public class DeviceReleaseTests
{
    [Fact]
    public void A_release_that_never_answers_is_given_up_on_rather_than_waited_on()
    {
        using var stuck = new ManualResetEventSlim(initialState: false);
        var letGo = false;

        var release = DeviceRelease.Start("will not let go", () =>
        {
            stuck.Wait(Timeout.Infinite);
            letGo = true;
        });

        try
        {
            var waited = Deadlines.Time(release.Dispose);

            waited.ShouldHaveWaitedTheDeadline();
            release.Abandoned.ShouldBeTrue();

            letGo.ShouldBeFalse();

            Deadlines.Time(release.Dispose).ShouldNotHaveSpentTheDeadline();
            release.Abandoned.ShouldBeTrue();
        }
        finally
        {
            stuck.Set();
        }
    }

    [Fact]
    public void A_release_that_answers_lets_go_once_and_promptly()
    {
        var released = 0;
        var release = DeviceRelease.Start("lets go", () => Interlocked.Increment(ref released));

        Deadlines.Time(release.Dispose).ShouldNotHaveSpentTheDeadline();
        release.Abandoned.ShouldBeFalse();
        released.ShouldBe(1);

        Deadlines.Time(release.Dispose).ShouldNotHaveSpentTheDeadline();
        release.Abandoned.ShouldBeFalse();
        released.ShouldBe(1);
    }

    [Theory]
    [InlineData("io")]
    [InlineData("denied")]
    [InlineData("com")]
    [InlineData("nothing anybody expected")]
    public void A_handle_that_refuses_to_close_does_not_take_the_process_with_it(string refusal)
    {
        var reached = false;

        var release = DeviceRelease.Start($"refuses to close, {refusal}", () =>
        {
            reached = true;

            throw refusal switch
            {
                "io" => new IOException("the disk would not let go"),
                "denied" => new UnauthorizedAccessException("not yours to close"),
                "com" => new COMException("the device would not let go"),
                _ => new InvalidOperationException("a defect in this code, and still not the end"),
            };
        });

        Deadlines.Time(release.Dispose).ShouldNotHaveSpentTheDeadline();

        release.Abandoned.ShouldBeFalse();
        reached.ShouldBeTrue();
    }
}
