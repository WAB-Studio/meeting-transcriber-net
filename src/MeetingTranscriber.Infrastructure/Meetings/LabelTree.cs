using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record LabelPath(IReadOnlyList<Label> Steps)
{
    public Label Deepest => Steps[^1];

    public IReadOnlyList<string> Names => [.. Steps.Select(step => step.Name)];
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
        [.. labels.Distinct().Select(PathTo).OrderBy(path => string.Join('\0', path.Names), StringComparer.Ordinal)];
}
