using System.Globalization;

namespace MeetingTranscriber.Domain.Time;

// Every instant the corpus stores: UTC, truncated to the millisecond, written in Format.
public readonly record struct UtcTimestamp : IComparable<UtcTimestamp>
{
    public const string Format = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    private UtcTimestamp(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        Value = utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMillisecond));
    }

    public DateTimeOffset Value { get; }

    private long UnixMilliseconds => Value.ToUnixTimeMilliseconds();

    public static UtcTimestamp From(DateTimeOffset value) => new(value);

    public static UtcTimestamp FromUnixMilliseconds(long milliseconds) =>
        new(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds));

    public static UtcTimestamp Parse(string text) => DateTimeOffset.TryParseExact(
            text,
            Format,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var value)
        ? new UtcTimestamp(value)
        : throw new ArgumentException($"'{text}' is not a timestamp in the '{Format}' format.", nameof(text));

    public int CompareTo(UtcTimestamp other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString(Format, CultureInfo.InvariantCulture);

    public static Duration operator -(UtcTimestamp later, UtcTimestamp earlier) =>
        Duration.FromMilliseconds(later.UnixMilliseconds - earlier.UnixMilliseconds);

    public static UtcTimestamp operator +(UtcTimestamp origin, Duration offset) =>
        FromUnixMilliseconds(origin.UnixMilliseconds + offset.Milliseconds);

    public static bool operator <(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) < 0;

    public static bool operator >(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) > 0;

    public static bool operator <=(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) <= 0;

    public static bool operator >=(UtcTimestamp left, UtcTimestamp right) => left.CompareTo(right) >= 0;
}
