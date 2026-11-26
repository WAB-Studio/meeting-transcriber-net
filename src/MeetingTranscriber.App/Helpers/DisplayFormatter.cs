using System.Globalization;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.App.Helpers;

internal static class DisplayFormatter
{
    public static string When(Meeting meeting)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        return meeting.Duration is { } length
            ? Beside(At(meeting.StartedAt), Long(length))
            : At(meeting.StartedAt);
    }

    public static string Beside(params string[] facts) => string.Join(" · ", facts);

    public static string Inside(params string[] path) => string.Join(" › ", path);

    public static string At(UtcTimestamp moment) => moment.Value.ToLocalTime()
        .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string TimeOfDay(UtcTimestamp moment) => moment.Value.ToLocalTime()
        .ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Year(UtcTimestamp moment) =>
        moment.Value.ToLocalTime().ToString("yyyy", CultureInfo.InvariantCulture);

    public static UtcTimestamp TheStartOfTheYear(int year) =>
        UtcTimestamp.From(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local));

    public static string Long(Duration length) =>
        length.ToTimeSpan().ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture);

    public static string Between(Duration from, Duration to) => $"{Long(from)} – {Long(to)}";

    public static string Which(Meeting meeting)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        return string.IsNullOrWhiteSpace(meeting.Title)
            ? At(meeting.StartedAt)
            : Beside(meeting.Title, At(meeting.StartedAt));
    }
}
