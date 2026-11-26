using System.Diagnostics;

namespace MeetingTranscriber.UiProbe;

// Asks again until something is there or the budget runs out, instead of a fixed pause that is
// slow on a fast run and too short on a slow one.
internal static class Poll
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    internal static T? Until<T>(TimeSpan budget, Func<T?> look)
        where T : class
    {
        var spent = Stopwatch.StartNew();
        while (true)
        {
            if (look() is { } found)
            {
                return found;
            }

            if (spent.Elapsed >= budget)
            {
                return null;
            }

            Thread.Sleep(Interval);
        }
    }
}
