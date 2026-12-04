using System.Globalization;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.App.Helpers;

internal static class DisplayFormatter
{
    public static string When(Meeting meeting) =>
        meeting.Duration is { } length ? Beside(At(meeting.StartedAt), Long(length)) : At(meeting.StartedAt);

    public static string Beside(params string[] facts) => string.Join(" · ", facts);

    public static string Inside(params string[] path) => string.Join(" › ", path);

    // A meeting type is written as a Nodex tag, which is what tells it from a project at the top.
    public static string Tagged(string type) => $"#{type}";

    public static string At(UtcTimestamp moment) => moment.Value.ToLocalTime()
        .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string TimeOfDay(UtcTimestamp moment) => moment.Value.ToLocalTime()
        .ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Year(UtcTimestamp moment) =>
        moment.Value.ToLocalTime().ToString("yyyy", CultureInfo.InvariantCulture);

    public static string Long(Duration length) =>
        length.ToTimeSpan().ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture);

    public static string Between(Duration from, Duration to) => $"{Long(from)} – {Long(to)}";

    // How a person is offered in a picker: the one the microphone belongs to is marked as me.
    public static string Offered(Person person) =>
        person.IsMe ? "Common_PersonIsMe".GetLocalized(person.DisplayName) : person.DisplayName;

    public static string Which(Meeting meeting) =>
        string.IsNullOrWhiteSpace(meeting.Title) ? At(meeting.StartedAt) : Beside(meeting.Title, At(meeting.StartedAt));
}
