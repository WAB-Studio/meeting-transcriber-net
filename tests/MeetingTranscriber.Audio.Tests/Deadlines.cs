using System.Diagnostics;

using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

internal static class Deadlines
{
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(50);

    internal static readonly TimeSpan Patience = CaptureLoop.StopsWithin;

    internal static void ShouldHaveWaitedTheDeadline(this TimeSpan waited) =>
        waited.ShouldBeGreaterThanOrEqualTo(CaptureLoop.StopsWithin - Slack);

    internal static void ShouldNotHaveSpentTheDeadline(this TimeSpan waited) =>
        waited.ShouldBeLessThan(CaptureLoop.StopsWithin - Slack);

    internal static TimeSpan Time(Action step)
    {
        var clock = Stopwatch.StartNew();
        step();
        return clock.Elapsed;
    }
}
