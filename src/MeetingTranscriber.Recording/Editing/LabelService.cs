using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording.Editing;

// What labels are put on: a meeting, or a person by hand.
public readonly record struct Labelled(Guid Id, bool IsAPerson);

public sealed record LabelUse(LabelPath Path, int Meetings);

public sealed record LabelledMeeting(Meeting Meeting, IReadOnlyList<LabelPath> Labels);

public sealed record LabelPage(LabelPath Path, IReadOnlyList<LabelledMeeting> Meetings);

public sealed class LabelService(TimeProvider clock) : ILabelService
{
    // Each label with the meetings its page lists: the active ones carrying it or any label inside it,
    // each meeting once however many of those it carries. One read of the links; every label on a
    // link's path is credited with its meeting, and the pairs are made distinct before counting.
    public IReadOnlyList<LabelUse> All(DirectoryInfo root)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        var tree = LabelTree.Read(context);
        var used = context.MeetingLabels
            .Where(link => context.Meetings.Any(meeting => meeting.Id == link.MeetingId && meeting.LifecycleState == LifecycleState.Active))
            .Select(link => new { link.LabelId, link.MeetingId })
            .AsEnumerable()
            .SelectMany(link => tree.PathTo(link.LabelId).Steps.Select(step => (Label: step.Id, link.MeetingId)))
            .Distinct()
            .CountBy(use => use.Label)
            .ToDictionary();

        return [.. tree.All.Select(path => new LabelUse(path, used.GetValueOrDefault(path.Deepest.Id)))];
    }

    public IReadOnlyList<Guid> Of(DirectoryInfo root, Labelled holder)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);

        return holder.IsAPerson
            ? [.. context.PersonLabels.Where(link => link.PersonId == holder.Id).Select(link => link.LabelId)]
            : [.. context.MeetingLabels.Where(link => link.MeetingId == holder.Id).Select(link => link.LabelId)];
    }

    public void Label(DirectoryInfo root, Labelled holder, IReadOnlyCollection<Guid> labels) => Relabel(root, labelling =>
    {
        if (!holder.IsAPerson)
        {
            return labelling.LabelMeeting(holder.Id, labels);
        }

        labelling.LabelPerson(holder.Id, labels);
        return [];
    });

    public Guid Create(DirectoryInfo root, Guid? parent, string name)
    {
        using var context = CorpusDatabase.Open(root);
        return new LabelRepository(context, clock).Create(parent, name).Id;
    }

    public void Rename(DirectoryInfo root, Guid label, string name)
    {
        using var context = CorpusDatabase.Open(root);
        using var renaming = context.Database.BeginTransaction();
        new LabelRepository(context, clock).Rename(label, name);
        renaming.Commit();
    }

    public void Move(DirectoryInfo root, Guid label, Guid? parent) => Relabel(root, labelling => labelling.Move(label, parent));

    public LabelReach Reach(DirectoryInfo root, Guid label)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        return new LabelRepository(context, clock).Reach(label);
    }

    public void Delete(DirectoryInfo root, Guid label) => Relabel(root, labelling => labelling.Delete(label));

    // Oldest first, with what each meeting is labelled under this one.
    public LabelPage Page(DirectoryInfo root, Guid label)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        var tree = LabelTree.Read(context);
        var under = tree.Under(label);
        var links = context.MeetingLabels.Where(link => under.Contains(link.LabelId)).ToArray();
        var ids = links.Select(link => link.MeetingId).ToArray();

        return new LabelPage(tree.PathTo(label), [.. context.Meetings
            .AsNoTracking()
            .Where(meeting => meeting.LifecycleState == LifecycleState.Active && ids.Contains(meeting.Id))
            .OrderBy(meeting => meeting.StartedAt)
            .AsEnumerable()
            .Select(meeting => new LabelledMeeting(meeting, tree.Paths(links.Where(link => link.MeetingId == meeting.Id).Select(link => link.LabelId))))]);
    }

    // A correction kept to a label reaches the meetings under it, so a meeting whose label paths change
    // is rendered again while any such correction exists (checked first: a delete cascades them away).
    // In the same transaction, so a render that fails leaves the labels as they were. A deleted meeting
    // keeps its rows but not its files, so only active ones are rendered.
    private void Relabel(DirectoryInfo root, Func<LabelRepository, IReadOnlyCollection<Guid>> change)
    {
        using var context = CorpusDatabase.Open(root);
        using var relabelling = context.Database.BeginTransaction();

        var scoped = context.TerminologyCorrections.Any(correction => correction.LabelId != null);
        var meetings = change(new LabelRepository(context, clock));

        if (scoped)
        {
            var now = UtcTimestamp.From(clock.GetUtcNow());
            var transcribed = context.Artifacts
                .Where(artifact => artifact.Kind == ArtifactKind.Transcript && meetings.Contains(artifact.MeetingId))
                .Where(artifact => context.Meetings.Any(meeting => meeting.Id == artifact.MeetingId && meeting.LifecycleState == LifecycleState.Active))
                .Select(artifact => artifact.MeetingId)
                .Distinct()
                .ToArray();

            foreach (var meeting in transcribed)
            {
                Rerenderer.RenderMeeting(context, meeting, now);
            }
        }

        relabelling.Commit();
    }
}
