using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record LabelReach(int Meetings, int Corrections, int Inside);

// Every write to the tree and to what carries a label. What changes a meeting's label paths marks its
// Nodex note as owed and returns the meetings, which the caller renders again when corrections are
// kept to labels.
public sealed class LabelRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public Label Create(Guid? parent, string name)
    {
        var tree = LabelTree.Read(context);

        if (parent is { } inside && tree.Depth(inside) >= Label.MaxDepth)
        {
            throw new LabelException(LabelRefusal.TooDeep, $"Label {inside} is as deep as a label goes.");
        }

        RefuseTaken(tree, parent, name, null);

        var now = Now;
        var label = new Label { Id = Guid.NewGuid(), ParentId = parent, Name = name.Trim(), CreatedAt = now, UpdatedAt = now };
        context.Labels.Add(label);
        context.SaveChanges();
        return label;
    }

    public void Rename(Guid labelId, string name)
    {
        var tree = LabelTree.Read(context);
        var label = context.Labels.Find(labelId)!;

        RefuseTaken(tree, label.ParentId, name, labelId);

        label.Name = name.Trim();
        label.UpdatedAt = Now;
        context.SaveChanges();
        NodexOutbox.Requeue(context, MeetingsUnder(tree.Under(labelId)), Now);
    }

    // Into a parent that already holds a label of the same name, the two become one: see Place.
    public IReadOnlyCollection<Guid> Move(Guid labelId, Guid? parent)
    {
        var tree = LabelTree.Read(context);
        var moved = tree.Under(labelId);

        if (parent is { } inside && moved.Contains(inside))
        {
            throw new ArgumentException($"Label {labelId} cannot go inside itself.", nameof(parent));
        }

        // The whole subtree goes down with it, so its deepest label is what must still fit.
        var depth = parent is { } above ? tree.Depth(above) + 1 : 0;
        if (depth + moved.Max(tree.Depth) - tree.Depth(labelId) > Label.MaxDepth)
        {
            throw new LabelException(LabelRefusal.TooDeep, $"Label {labelId} and what is inside it would be too deep there.");
        }

        var meetings = MeetingsUnder(moved);
        var people = context.PersonLabels.Where(link => moved.Contains(link.LabelId)).Select(link => link.PersonId).Distinct().ToArray();

        // Merged into a label of the same name, the corrections kept to it reach that label's meetings too.
        var label = context.Labels.Find(labelId)!;
        var reached = tree.Named(parent, label.Name) is { } same && same.Id != labelId
            && context.TerminologyCorrections.Any(correction => correction.LabelId != null && moved.Contains(correction.LabelId.Value))
            ? MeetingsUnder(tree.Under(same.Id))
            : [];

        Place(label, parent);

        // A meeting or person that also carried the new parent now holds it twice: once implied.
        var after = LabelTree.Read(context);
        context.MeetingLabels.RemoveRange(Shallower(after, context.MeetingLabels.Where(link => meetings.Contains(link.MeetingId)).ToArray(), link => link.MeetingId, link => link.LabelId));
        context.PersonLabels.RemoveRange(Shallower(after, context.PersonLabels.Where(link => people.Contains(link.PersonId)).ToArray(), link => link.PersonId, link => link.LabelId));
        context.SaveChanges();

        NodexOutbox.Requeue(context, meetings, Now);
        return [.. meetings.Union(reached)];
    }

    // The labels inside it, its links to meetings and people, and the corrections kept to them go with
    // it: the database cascades. The meetings themselves stay.
    public IReadOnlyCollection<Guid> Delete(Guid labelId)
    {
        var meetings = MeetingsUnder(LabelTree.Read(context).Under(labelId));
        context.Labels.Where(label => label.Id == labelId).ExecuteDelete();
        NodexOutbox.Requeue(context, meetings, Now);
        return meetings;
    }

    // Counted as the tree counts them: active meetings only.
    public LabelReach Reach(Guid labelId)
    {
        var under = LabelTree.Read(context).Under(labelId);
        var meetings = MeetingsUnder(under);

        return new LabelReach(
            context.Meetings.Count(meeting => meetings.Contains(meeting.Id) && meeting.LifecycleState == LifecycleState.Active),
            context.TerminologyCorrections.Count(correction => correction.LabelId != null && under.Contains(correction.LabelId.Value)),
            under.Length - 1);
    }

    // Only the deepest of each path is stored: TechSed › Isolario keeps Isolario, and TechSed is implied.
    public IReadOnlyCollection<Guid> LabelMeeting(Guid meeting, IEnumerable<Guid> labels)
    {
        var wanted = LabelTree.Read(context).Deepest(labels);
        var held = context.MeetingLabels.Where(link => link.MeetingId == meeting).ToArray();

        if (held.Select(link => link.LabelId).ToHashSet().SetEquals(wanted))
        {
            return [];
        }

        context.MeetingLabels.RemoveRange(held.Where(link => !wanted.Contains(link.LabelId)));
        context.MeetingLabels.AddRange(wanted
            .Where(label => held.All(link => link.LabelId != label))
            .Select(label => new MeetingLabel { MeetingId = meeting, LabelId = label, CreatedAt = Now }));
        context.SaveChanges();

        NodexOutbox.Requeue(context, [meeting], Now);
        return [meeting];
    }

    public void LabelPerson(Guid person, IEnumerable<Guid> labels)
    {
        var wanted = LabelTree.Read(context).Deepest(labels);
        var held = context.PersonLabels.Where(link => link.PersonId == person).ToArray();

        context.PersonLabels.RemoveRange(held.Where(link => !wanted.Contains(link.LabelId)));
        context.PersonLabels.AddRange(wanted
            .Where(label => held.All(link => link.LabelId != label))
            .Select(label => new PersonLabel { PersonId = person, LabelId = label, CreatedAt = Now }));
        context.SaveChanges();
    }

    private static void RefuseTaken(LabelTree tree, Guid? parent, string name, Guid? renaming)
    {
        if (tree.Named(parent, name) is { } taken && taken.Id != renaming)
        {
            throw new LabelException(LabelRefusal.NameTaken, $"There is already a label \"{taken.Name}\" there.");
        }
    }

    // Merging: what the moved label holds goes to the one already there, its sub-labels merging the
    // same way one level down, and only then is the moved label deleted, so its cascade finds nothing.
    // The corrections kept to it move before that delete, or the cascade would take them.
    private void Place(Label label, Guid? parent)
    {
        if (LabelTree.Read(context).Named(parent, label.Name) is not { } same || same.Id == label.Id)
        {
            label.ParentId = parent;
            label.UpdatedAt = Now;
            context.SaveChanges();
            return;
        }

        foreach (var child in context.Labels.Where(child => child.ParentId == label.Id).ToArray())
        {
            Place(child, same.Id);
        }

        var meetingsThere = context.MeetingLabels.Where(link => link.LabelId == same.Id).Select(link => link.MeetingId).ToHashSet();
        foreach (var link in context.MeetingLabels.Where(link => link.LabelId == label.Id).ToArray())
        {
            context.MeetingLabels.Remove(link);
            if (!meetingsThere.Contains(link.MeetingId))
            {
                context.MeetingLabels.Add(new MeetingLabel { MeetingId = link.MeetingId, LabelId = same.Id, CreatedAt = link.CreatedAt });
            }
        }

        var peopleThere = context.PersonLabels.Where(link => link.LabelId == same.Id).Select(link => link.PersonId).ToHashSet();
        foreach (var link in context.PersonLabels.Where(link => link.LabelId == label.Id).ToArray())
        {
            context.PersonLabels.Remove(link);
            if (!peopleThere.Contains(link.PersonId))
            {
                context.PersonLabels.Add(new PersonLabel { PersonId = link.PersonId, LabelId = same.Id, CreatedAt = link.CreatedAt });
            }
        }

        foreach (var correction in context.TerminologyCorrections.Where(correction => correction.LabelId == label.Id).ToArray())
        {
            correction.LabelId = same.Id;
        }

        context.SaveChanges();
        context.Labels.Remove(label);
        context.SaveChanges();
    }

    private static IEnumerable<T> Shallower<T>(LabelTree tree, IEnumerable<T> links, Func<T, Guid> owner, Func<T, Guid> label) =>
        links.GroupBy(owner).SelectMany(held =>
        {
            var deepest = tree.Deepest(held.Select(label));
            return held.Where(link => !deepest.Contains(label(link)));
        });

    private Guid[] MeetingsUnder(Guid[] labels) =>
        [.. context.MeetingLabels.Where(link => labels.Contains(link.LabelId)).Select(link => link.MeetingId).Distinct()];
}
