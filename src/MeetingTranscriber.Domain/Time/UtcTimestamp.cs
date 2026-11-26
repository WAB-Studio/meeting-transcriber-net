using System.Globalization;

namespace MeetingTranscriber.Domain.Time;

public readonly record struct UtcTimestamp : IComparable<UtcTimestamp>
{
    public const string Format = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    private UtcTimestamp(DateTimeOffset value)
    {
        Value = Normalize(value);
        if (Value == default)
        {
            throw new ArgumentOutOfRangeException(
                nameof(value), value, "Year one is not an instant; it is what an unassigned timestamp looks like.");
        }
    }

    public DateTimeOffset Value { get; }

    private bool IsSet => Value != default;

    private long UnixMilliseconds => Value.ToUnixTimeMilliseconds();

    public static UtcTimestamp From(DateTimeOffset value) => new(value);

    public static UtcTimestamp From(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc or DateTimeKind.Local => new UtcTimestamp(new DateTimeOffset(value)),
        _ => throw new ArgumentException(
            "A DateTime with an unspecified kind names no instant; give it a kind first.",
            nameof(value)),
    };

    public static UtcTimestamp FromUnixMilliseconds(long milliseconds) =>
        new(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds));

    public static UtcTimestamp Parse(string text)
    {
        if (!DateTimeOffset.TryParseExact(
                text,
                Format,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var value))
        {
            throw new ArgumentException($"'{text}' is not a timestamp in the '{Format}' format.", nameof(text));
        }

        return new UtcTimestamp(value);
    }

    public int CompareTo(UtcTimestamp other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString(Format, CultureInfo.InvariantCulture);

    public string ToStorage() => IsSet
        ? ToString()
        : throw new InvalidOperationException(
            "A timestamp was never assigned. Year one is not something to write into a corpus.");

    public static Duration operator -(UtcTimestamp later, UtcTimestamp earlier) =>
        Duration.FromMilliseconds(later.UnixMilliseconds - earlier.UnixMilliseconds);

    public static UtcTimestamp operator +(UtcTimestamp origin, Duration offset) =>
        FromUnixMilliseconds(origin.UnixMilliseconds + offset.Milliseconds);

    public static bool operator <(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) < 0;

    public static bool operator >(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) > 0;

    public static bool operator <=(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) <= 0;

    public static bool operator >=(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) >= 0;

    private static DateTimeOffset Normalize(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }
}
