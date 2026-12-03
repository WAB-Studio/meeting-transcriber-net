using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Processing.Summaries;

// Once a summary is filed, one cheap Claude Code run (Haiku, low effort) proposes labels for the
// meeting. It spends the owner's quota, so it is not made when they turned it off, when there is no
// label to choose, or when the meeting is already labelled. It never creates a label: only what names
// a label already in the tree is kept, and only on a meeting still unlabelled when it is written.
public static class LabelSuggestion
{
    public const string Model = "haiku";

    public const string Effort = "low";

    private const string Inside = " › ";

    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Instructions { get; } = """
        You are given one meeting's title and abstract, and the labels its owner files meetings under, as
        meeting.json. Read nothing else: you have no tools.

        - labels is every label there is: its id, and its path from the outermost label in.
        - labels_of_who_spoke are labels the people who spoke in this meeting already carry. They hint at
          where the meeting belongs; they are not the answer.

        Choose the labels this meeting belongs under, only from labels: on each path, the deepest label
        that fits. Choose only what clearly fits, and nothing when nothing does. Never make up a label.

        Answer with one JSON object and nothing before or after it: {"labels": ["<id>"]}, each entry the
        id of a chosen label exactly as labels gives it.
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

        using (var context = CorpusDatabase.Open(root))
        {
            var labels = LabelTree.Read(context);
            tree = labels.All;

            if (!new CorpusSettings(context).SuggestsLabels() || tree.Count == 0 || IsLabelled(context, meetingId))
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
                    labels_of_who_spoke = labels.Paths(spoke.SelectMany(person => manual[person].Concat(learned[person]))).Select(Written),
                },
                Options);
        }

        var answer = await provider.AskAsync(new Question(Instructions, input, Model, Effort), stopping).ConfigureAwait(false);
        if (answer is not SummaryProviderAnswer.Extracted extracted || Chosen(extracted.Output, tree) is not { Length: > 0 } chosen)
        {
            return;
        }

        // Read again inside the write: the owner may have labelled it while Claude Code answered.
        Rerenderer.Relabel(root, clock, (context, labelling) => IsLabelled(context, meetingId) ? [] : labelling.LabelMeeting(meetingId, chosen));
    }

    // Each entry names a label by id or by its exact path; anything else, or an answer that is not
    // that shape at all, is dropped.
    private static Guid[] Chosen(byte[] output, IReadOnlyList<LabelPath> tree)
    {
        string[] said;
        try
        {
            said = JsonSerializer.Deserialize<Answer>(output)?.Labels ?? [];
        }
        catch (JsonException)
        {
            return [];
        }

        return [.. tree
            .Where(path => said.Any(one => (Guid.TryParse(one, out var id) && id == path.Deepest.Id) || one == Written(path)))
            .Select(path => path.Deepest.Id)];
    }

    private static bool IsLabelled(CorpusDbContext context, Guid meetingId) =>
        context.MeetingLabels.Any(link => link.MeetingId == meetingId);

    private static string Written(LabelPath path) => string.Join(Inside, path.Names);

    private sealed record Answer([property: JsonPropertyName("labels")] string[]? Labels);
}
