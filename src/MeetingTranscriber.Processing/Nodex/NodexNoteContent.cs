using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Nodex;

// What a meeting's note says: the summary shown for it, never the transcript. Text is everything
// between the title line and "## Anexos", the section other tools append to and the sync never rewrites.
public sealed partial record NodexNoteContent(string BaseTitle, DateTime LocalStart, string? Folder, string Text)
{
    public const string AnnexesHeading = "## Anexos";

    public const int LongestBody = 100_000;

    private sealed record Words(
        string Date, string Duration, string People, string Tags, string Decisions, string Actions, string Questions, string Due, string Untitled);

    private static readonly Words Spanish = new("Fecha", "Duración", "Participantes", "Etiquetas", "Decisiones", "Acciones", "Preguntas abiertas", "para el", "Reunión");

    private static readonly Words English = new("Date", "Duration", "Participants", "Tags", "Decisions", "Actions", "Open questions", "due", "Meeting");

    // Offered in this order until Nodex takes one: date and name, then the time it started, then a counter.
    public IEnumerable<string> Titles()
    {
        yield return NodexNames.Clean(BaseTitle);

        var startedAt = LocalStart.ToString("HHmm", CultureInfo.InvariantCulture);
        foreach (var suffix in Enumerable.Range(1, 9).Select(count => count == 1 ? $" {startedAt}" : $" {startedAt} {count}"))
        {
            yield return NodexNames.Clean(BaseTitle, NodexNames.Longest - suffix.Length) + suffix;
        }
    }

    public string Body(string title, string annexes)
    {
        var ours = $"# {title}\n\n{Text}";
        var room = LongestBody - annexes.Length - 2;
        return $"{(ours.Length > room && room > 0 ? ours[..room] : ours).TrimEnd()}\n\n{annexes}";
    }

    // Everything from the "## Anexos" heading to the end, exactly as it stands.
    public static string AnnexesOf(string body) =>
        AnnexesLine().Match(body) is { Success: true } heading ? body[heading.Index..] : $"{AnnexesHeading}\n";

    public static NodexNoteContent? Of(CorpusDbContext context, Guid meetingId, TimeZoneInfo zone, TimeProvider clock)
    {
        var meetings = new MeetingRepository(context, clock);
        if (meetings.SummaryShown(meetingId) is not { } run)
        {
            return null;
        }

        var meeting = meetings.Row(meetingId);
        var words = meeting.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? English : Spanish;
        var start = TimeZoneInfo.ConvertTime(meeting.StartedAt.Value, zone).DateTime;

        var summary = context.Summaries.AsNoTracking().First(row => row.ExtractionRunId == run);
        var decisions = context.Decisions.AsNoTracking().Where(row => row.ExtractionRunId == run).OrderBy(row => row.Ordinal).Select(row => row.Statement).ToArray();
        var actions = context.ActionItems.AsNoTracking().Where(row => row.ExtractionRunId == run).OrderBy(row => row.Ordinal).Select(row => new { row.Statement, row.DueDate }).ToArray();
        var questions = context.OpenQuestions.AsNoTracking().Where(row => row.ExtractionRunId == run).OrderBy(row => row.Ordinal).Select(row => row.Question).ToArray();

        // Speakers are stored as labels: the summary names a voice by its label, the note by the person put on it.
        var named = context.SpeakerAssignments.AsNoTracking()
            .Where(row => row.MeetingId == meetingId)
            .Join(context.People.AsNoTracking(), row => row.PersonId, person => person.Id, (row, person) => new { row.SpeakerLabel, person.DisplayName })
            .ToArray()
            .OrderBy(voice => voice.SpeakerLabel, StringComparer.Ordinal)
            .ToArray();
        var links = named.ToDictionary(voice => voice.SpeakerLabel, voice => NodexNames.Link(voice.DisplayName), StringComparer.Ordinal);
        string Named(string text) => SpeakerLabel().Replace(text, label => links.GetValueOrDefault(label.Value, label.Value));

        IReadOnlyList<IReadOnlyList<string>> filed =
        [
            .. new MeetingClassificationRepository(context, clock).Filing(meetingId)
                .Select(place => (IReadOnlyList<string>)[.. place.Path.Nodes.Select(node => node.Name)]),
        ];

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"- {words.Date}: {start:yyyy-MM-dd HH:mm}\n");
        if (meeting.Duration is { } length)
        {
            var minutes = (int)Math.Round(length.Milliseconds / 60_000.0);
            text.Append(CultureInfo.InvariantCulture, $"- {words.Duration}: {(minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} min" : $"{minutes} min")}\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"- meeting_id: {meetingId}\n");
        if (named.Length > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {words.People}: {string.Join(", ", links.Values.Distinct())}\n");
        }

        if (NodexNames.Tags(filed) is { Count: > 0 } tags)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {words.Tags}: {string.Join(' ', tags)}\n");
        }

        foreach (var paragraph in new[] { summary.Abstract, summary.Body }.Where(paragraph => !string.IsNullOrWhiteSpace(paragraph)))
        {
            text.Append('\n').Append(Named(paragraph!.Trim())).Append('\n');
        }

        Section(text, words.Decisions, decisions.Select(Named));
        Section(text, words.Actions, actions.Select(action => Named(action.Statement)
            + (action.DueDate is { } due ? string.Create(CultureInfo.InvariantCulture, $" ({words.Due} {due:yyyy-MM-dd})") : string.Empty)));
        Section(text, words.Questions, questions.Select(Named));

        return new NodexNoteContent(
            string.Create(CultureInfo.InvariantCulture, $"{start:yyyy-MM-dd} {(string.IsNullOrWhiteSpace(meeting.Title) ? words.Untitled : meeting.Title)}"),
            start,
            NodexNames.Folder(filed),
            text.ToString().TrimEnd());
    }

    private static void Section(StringBuilder text, string heading, IEnumerable<string> items)
    {
        var listed = items.ToArray();
        if (listed.Length == 0)
        {
            return;
        }

        text.Append(CultureInfo.InvariantCulture, $"\n## {heading}\n\n");
        foreach (var item in listed)
        {
            text.Append("- ").Append(item).Append('\n');
        }
    }

    [GeneratedRegex(@"\b(?:ch\d+:)?speaker_\d+\b")]
    private static partial Regex SpeakerLabel();

    [GeneratedRegex(@"(?m)^## Anexos[ \t]*\r?$")]
    private static partial Regex AnnexesLine();
}
