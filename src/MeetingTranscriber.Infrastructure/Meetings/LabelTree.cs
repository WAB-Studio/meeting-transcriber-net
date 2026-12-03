using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record LabelPath(IReadOnlyList<Label> Steps)
{
    public Label Deepest => Steps[^1];

    public IReadOnlyList<string> Names => [.. Steps.Select(step => step.Name)];

    public bool Holds(Guid label) => Steps.Any(step => step.Id == label);

    // Every word typed is somewhere in the path, so "tech cor" finds TechSed › Corresur.
    public bool Matches(string typed)
    {
        var path = Spellings.Folded(string.Join(' ', Names));
        return Spellings.WordsOf(typed).All(word => path.Contains(Spellings.Folded(word), StringComparison.Ordinal));
    }
}

// The whole tree read at once: it is one person's, three levels deep.
public sealed class LabelTree
{
    private readonly Dictionary<Guid, Label> _labels;

    private LabelTree(Dictionary<Guid, Label> labels) => _labels = labels;

    public IReadOnlyList<LabelPath> All => Paths(_labels.Keys);

    public static LabelTree Read(CorpusDbContext context) =>
        new(context.Labels.AsNoTracking().ToDictionary(label => label.Id));

    public static IReadOnlyList<LabelPath> OfMeeting(CorpusDbContext context, Guid meetingId) =>
        Read(context).Paths(context.MeetingLabels.Where(link => link.MeetingId == meetingId).Select(link => link.LabelId).ToArray());

    public LabelPath PathTo(Guid label)
    {
        var up = new List<Label>();
        for (Label? step = _labels[label]; step is not null; step = step.ParentId is { } parent ? _labels[parent] : null)
        {
            up.Add(step);
        }

        up.Reverse();
        return new LabelPath(up);
    }

    // Root first and each label right after the one it is inside.
    public IReadOnlyList<LabelPath> Paths(IEnumerable<Guid> labels) =>
        [.. labels.Distinct().Select(PathTo).OrderBy(path => string.Join('\0', path.Names), StringComparer.OrdinalIgnoreCase)];

    // The label and everything inside it.
    public Guid[] Under(Guid label) => [.. _labels.Keys.Where(id => PathTo(id).Holds(label))];

    // A root is at depth 0.
    public int Depth(Guid label) => PathTo(label).Steps.Count - 1;

    // Names are told apart regardless of case, so "corresur" beside "Corresur" is the same label.
    public Label? Named(Guid? parent, string name) => _labels.Values.FirstOrDefault(label =>
        label.ParentId == parent && string.Equals(label.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    // A label is stored only where nothing deeper on its path is: its ancestors are implied.
    public IReadOnlyList<Guid> Deepest(IEnumerable<Guid> labels)
    {
        var paths = labels.Distinct().Select(PathTo).ToArray();
        return [.. paths.Where(path => !paths.Any(other => other != path && other.Holds(path.Deepest.Id))).Select(path => path.Deepest.Id)];
    }
}
