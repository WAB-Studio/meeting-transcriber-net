using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Cli;

// The machine's clock and never an argument: it dates paid artifacts.
internal static class Clock
{
    public static UtcTimestamp Now() => UtcTimestamp.From(TimeProvider.System.GetUtcNow());
}
