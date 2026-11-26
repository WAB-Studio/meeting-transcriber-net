namespace MeetingTranscriber.Domain.Time;

public readonly record struct Duration : IComparable<Duration>
{
    private Duration(long milliseconds) => Milliseconds = milliseconds;

    public static Duration Zero => default;

    public long Milliseconds { get; }

    public static Duration FromMilliseconds(long milliseconds)
    {
        if (milliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(milliseconds), milliseconds, "A duration is never negative.");
        }

        return new Duration(milliseconds);
    }

    public static Duration FromTimeSpan(TimeSpan value) => FromMilliseconds((long)value.TotalMilliseconds);

    public static Duration FromSeconds(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "A duration is a number of seconds.");
        }

        return FromMilliseconds((long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero));
    }

    public TimeSpan ToTimeSpan() => TimeSpan.FromMilliseconds(Milliseconds);

    public int CompareTo(Duration other) => Milliseconds.CompareTo(other.Milliseconds);

    public override string ToString() => $"{Milliseconds} ms";

    public static Duration operator +(Duration left, Duration right) =>
        FromMilliseconds(left.Milliseconds + right.Milliseconds);

    public static Duration operator -(Duration left, Duration right) =>
        FromMilliseconds(left.Milliseconds - right.Milliseconds);

    public static bool operator <(Duration left, Duration right) => left.CompareTo(right) < 0;

    public static bool operator >(Duration left, Duration right) => left.CompareTo(right) > 0;

    public static bool operator <=(Duration left, Duration right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Duration left, Duration right) => left.CompareTo(right) >= 0;
}
