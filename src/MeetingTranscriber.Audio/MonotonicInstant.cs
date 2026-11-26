using System.Diagnostics;

namespace MeetingTranscriber.Audio;

public readonly record struct MonotonicInstant : IComparable<MonotonicInstant>
{
    public const long TicksPerSecond = 10_000_000;

    private MonotonicInstant(long ticks) => Ticks = ticks;

    public long Ticks { get; }

    public static MonotonicInstant FromTicks(long ticks) => new(ticks);

    public static MonotonicInstant FromMilliseconds(double milliseconds)
    {
        if (!double.IsFinite(milliseconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(milliseconds), milliseconds, "An instant is a number of milliseconds.");
        }

        return new MonotonicInstant((long)Math.Round(milliseconds * (TicksPerSecond / 1000)));
    }

    public static MonotonicInstant Now() =>
        new((long)((Int128)Stopwatch.GetTimestamp() * TicksPerSecond / Stopwatch.Frequency));

    public long Since(MonotonicInstant earlier) => Ticks - earlier.Ticks;

    public int CompareTo(MonotonicInstant other) => Ticks.CompareTo(other.Ticks);

    public override string ToString() => $"{Ticks / (double)TicksPerSecond:0.000} s";

    public static bool operator <(MonotonicInstant left, MonotonicInstant right) => left.Ticks < right.Ticks;

    public static bool operator >(MonotonicInstant left, MonotonicInstant right) => left.Ticks > right.Ticks;

    public static bool operator <=(MonotonicInstant left, MonotonicInstant right) => left.Ticks <= right.Ticks;

    public static bool operator >=(MonotonicInstant left, MonotonicInstant right) => left.Ticks >= right.Ticks;
}
