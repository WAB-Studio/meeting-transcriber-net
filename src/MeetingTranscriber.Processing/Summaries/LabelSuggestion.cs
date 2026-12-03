using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Summaries;

// Once a summary is filed, one cheap Claude Code run (Haiku, low effort) proposes the meeting's projects
// and types. It spends the owner's quota, so it is not made when they turned it off, when there is
// nothing to choose from, or when the meeting already has a project or a type. It never creates either:
// only what names one already there is kept, and only on a meeting still unfiled when it is written.
public static class LabelSuggestion
{
    public const string Model = "haiku";

    public const string Effort = "low";

    private const string Inside = " › ";

    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Instructions { get; } = """
        You are given one meeting's title and abstract, and how its owner files meetings, as
        meeting.json. Read nothing else: you have no tools.

        - labels are projects: who or what a meeting belongs to. Each has its id and its path from the
          outermost project in.
        - types are kinds of meeting (a demo, a daily…), the same in every project. Each has its id and
          its name.
        - labels_of_who_spoke are projects the people who spoke in this meeting already carry. They hint
          at where the meeting belongs; they are not the answer.

        Choose the projects this meeting belongs to, only from labels: on each path, the deepest one that
        fits. Choose the types it was, only from types. Choose only what clearly fits, and nothing when
        nothing does. Never make up a project or a type.

        Answer with one JSON object and nothing before or after it: {"labels": ["<id>"], "types": ["<id>"]},
        each entry the id of a chosen project or type exactly as given.
        """;

    public static async Task SuggestAsync(
        DirectoryInfo root,
        Guid meetingId,
        ExtractionDocument summary,
        ISummaryProvider provider,
        TimeProvider clock,
        CancellationToken stopping)
    {
        string input;
        IReadOnlyList<LabelPath> tree;
        MeetingType[] types;

        using (var context = CorpusDatabase.Open(root))
        {
            var labels = LabelTree.Read(context);
            tree = labels.All;
            types = [.. context.MeetingTypes.AsNoTracking()];

            if (!new CorpusSettings(context).SuggestsLabels() || (tree.Count == 0 && types.Length == 0) || IsFiled(context, meetingId))
            {
                return;
            }

            // Not the owner: they speak in every meeting, so their labels are the whole tree in use.
            var spoke = context.SpeakerAssignments
                .Where(voice => voice.MeetingId == meetingId && !context.People.Any(person => person.Id == voice.PersonId && person.IsMe))
                .Select(voice => voice.PersonId)
                .ToArray();
            var manual = PeopleLabels.Manual(context);
            var learned = PeopleLabels.Learned(context);

            input = JsonSerializer.Serialize(
                new
                {
                    title = summary.Title,
                    @abstract = summary.Abstract,
                    labels = tree.Select(path => new { id = path.Deepest.Id, path = Written(path) }),
                    types = types.Select(type => new { id = type.Id, name = type.Name }),
                    labels_of_who_spoke = labels.Paths(spoke.SelectMany(person => manual[person].Concat(learned[person]))).Select(Written),
                },
                Options);
        }

        var answer = await provider.AskAsync(new Question(Instructions, input, Model, Effort), stopping).ConfigureAwait(false);
        if (answer is not SummaryProviderAnswer.Extracted extracted)
        {
            return;
        }

        var (projects, kinds) = Chosen(extracted.Output, tree, types);
        if (projects.Length == 0 && kinds.Length == 0)
        {
            return;
        }

        // Read again inside the write: the owner may have filed it while Claude Code answered.
        Rerenderer.Relabel(root, clock, (context, labelling) =>
        {
            if (IsFiled(context, meetingId))
            {
                return [];
            }

            new MeetingTypeRepository(context, clock).TypeMeeting(meetingId, kinds);
            return labelling.LabelMeeting(meetingId, projects);
        });
    }

    // Each entry names a project by id or by its exact path, and a type by id or by its name; anything
    // else, or an answer that is not that shape at all, is dropped.
    private static (Guid[] Projects, Guid[] Types) Chosen(byte[] output, IReadOnlyList<LabelPath> tree, MeetingType[] types)
    {
        Answer? said;
        try
        {
            said = JsonSerializer.Deserialize<Answer>(output);
        }
        catch (JsonException)
        {
            return ([], []);
        }

        var labels = said?.Labels ?? [];
        var kinds = said?.Types ?? [];

        return (
            [.. tree
                .Where(path => labels.Any(one => Names(one, path.Deepest.Id) || one == Written(path)))
                .Select(path => path.Deepest.Id)],
            [.. types
                .Where(type => kinds.Any(one => Names(one, type.Id) || string.Equals(one, type.Name, StringComparison.OrdinalIgnoreCase)))
                .Select(type => type.Id)]);
    }

    private static bool Names(string said, Guid id) => Guid.TryParse(said, out var named) && named == id;

    private static bool IsFiled(CorpusDbContext context, Guid meetingId) =>
        context.MeetingLabels.Any(link => link.MeetingId == meetingId) || context.MeetingTypeLinks.Any(link => link.MeetingId == meetingId);

    private static string Written(LabelPath path) => string.Join(Inside, path.Names);

    private sealed record Answer(
        [property: JsonPropertyName("labels")] string[]? Labels,
        [property: JsonPropertyName("types")] string[]? Types);
}
