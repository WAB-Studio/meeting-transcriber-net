using System.Diagnostics;

namespace MeetingTranscriber.Audio;

// The QPC clock WASAPI stamps every packet with, in 100 ns ticks. Kept in raw ticks rather than
// domain milliseconds: drift is parts per million, and rounding each packet would bury it.
public readonly record struct MonotonicInstant : IComparable<MonotonicInstant>
{
    public const long TicksPerSecond = 10_000_000;

    private MonotonicInstant(long ticks) => Ticks = ticks;

    public long Ticks { get; }

    public static MonotonicInstant FromTicks(long ticks) => new(ticks);

    public static MonotonicInstant Now() =>
        new((long)((Int128)Stopwatch.GetTimestamp() * TicksPerSecond / Stopwatch.Frequency));

    public long Since(MonotonicInstant earlier) => Ticks - earlier.Ticks;

    // The timeline's origin is the earliest anchor, found with Min, which needs this.
    public int CompareTo(MonotonicInstant other) => Ticks.CompareTo(other.Ticks);

    public override string ToString() => $"{Ticks / (double)TicksPerSecond:0.000} s";

    public static bool operator <(MonotonicInstant left, MonotonicInstant right) => left.Ticks < right.Ticks;

    public static bool operator >(MonotonicInstant left, MonotonicInstant right) => left.Ticks > right.Ticks;
}
