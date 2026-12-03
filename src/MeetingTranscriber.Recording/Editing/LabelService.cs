using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording.Editing;

// What labels are put on: a meeting, or a person by hand.
public readonly record struct Labelled(Guid Id, bool IsAPerson);

public sealed record LabelUse(LabelPath Path, int Meetings);

public sealed record TypeUse(Guid Id, string Name, int Meetings)
{
    // Every word typed is in the name, as a project's path is matched.
    public bool Matches(string typed) =>
        Spellings.WordsOf(typed).All(word => Spellings.Folded(Name).Contains(Spellings.Folded(word), StringComparison.Ordinal));
}

public sealed record LabelledMeeting(Meeting Meeting, IReadOnlyList<LabelPath> Labels, IReadOnlyList<string> Types);

// A project's page has its path; a type's has only its name.
public sealed record LabelPage(IReadOnlyList<(Guid Id, string Name)> Path, bool IsAType, IReadOnlyList<LabelledMeeting> Meetings);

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

    public void Label(DirectoryInfo root, Labelled holder, IReadOnlyCollection<Guid> labels) => Rerenderer.Relabel(root, clock, (_, labelling) =>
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

    public void Move(DirectoryInfo root, Guid label, Guid? parent) => Rerenderer.Relabel(root, clock, (_, labelling) => labelling.Move(label, parent));

    public LabelReach Reach(DirectoryInfo root, Guid label)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        return new LabelRepository(context, clock).Reach(label);
    }

    public void Delete(DirectoryInfo root, Guid label) => Rerenderer.Relabel(root, clock, (_, labelling) => labelling.Delete(label));

    // Oldest first. Under a project, each meeting with what it is labelled under it; under a type, with
    // every project it is in. Either way with its types.
    public LabelPage Page(DirectoryInfo root, Guid label)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        var tree = LabelTree.Read(context);
        var type = context.MeetingTypes.AsNoTracking().FirstOrDefault(type => type.Id == label);
        var under = type is null ? tree.Under(label) : null;
        var ids = type is null
            ? context.MeetingLabels.Where(link => under!.Contains(link.LabelId)).Select(link => link.MeetingId).ToArray()
            : context.MeetingTypeLinks.Where(link => link.MeetingTypeId == label).Select(link => link.MeetingId).ToArray();
        var links = context.MeetingLabels.Where(link => ids.Contains(link.MeetingId)).AsEnumerable()
            .Where(link => under is null || under.Contains(link.LabelId))
            .ToArray();
        var types = context.MeetingTypeLinks.Where(link => ids.Contains(link.MeetingId))
            .Join(context.MeetingTypes, link => link.MeetingTypeId, type => type.Id, (link, type) => new { link.MeetingId, type.Name })
            .ToArray();

        return new LabelPage(
            type is null ? [.. tree.PathTo(label).Steps.Select(step => (step.Id, step.Name))] : [(type.Id, type.Name)],
            type is not null,
            [.. context.Meetings
                .AsNoTracking()
                .Where(meeting => meeting.LifecycleState == LifecycleState.Active && ids.Contains(meeting.Id))
                .OrderBy(meeting => meeting.StartedAt)
                .AsEnumerable()
                .Select(meeting => new LabelledMeeting(
                    meeting,
                    tree.Paths(links.Where(link => link.MeetingId == meeting.Id).Select(link => link.LabelId)),
                    [.. types.Where(one => one.MeetingId == meeting.Id).Select(one => one.Name).Order(StringComparer.CurrentCultureIgnoreCase)]))]);
    }

    // Each type with its active meetings, by name.
    public IReadOnlyList<TypeUse> Types(DirectoryInfo root)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        var used = context.MeetingTypeLinks
            .Where(link => context.Meetings.Any(meeting => meeting.Id == link.MeetingId && meeting.LifecycleState == LifecycleState.Active))
            .GroupBy(link => link.MeetingTypeId)
            .Select(group => new { group.Key, Meetings = group.Count() })
            .ToDictionary(use => use.Key, use => use.Meetings);

        return [.. context.MeetingTypes.AsNoTracking().AsEnumerable()
            .Select(type => new TypeUse(type.Id, type.Name, used.GetValueOrDefault(type.Id)))
            .OrderBy(use => use.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public IReadOnlyList<Guid> TypesOf(DirectoryInfo root, Guid meeting)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        return [.. context.MeetingTypeLinks.Where(link => link.MeetingId == meeting).Select(link => link.MeetingTypeId)];
    }

    public void SetTypes(DirectoryInfo root, Guid meeting, IReadOnlyCollection<Guid> types) =>
        Typing(root, typing => typing.TypeMeeting(meeting, types));

    public Guid CreateType(DirectoryInfo root, string name)
    {
        using var context = CorpusDatabase.Open(root);
        return new MeetingTypeRepository(context, clock).Create(name).Id;
    }

    public void RenameType(DirectoryInfo root, Guid type, string name) => Typing(root, typing => typing.Rename(type, name));

    public void DeleteType(DirectoryInfo root, Guid type) => Typing(root, typing => typing.Delete(type));

    private void Typing(DirectoryInfo root, Action<MeetingTypeRepository> change)
    {
        using var context = CorpusDatabase.Open(root);
        using var typing = context.Database.BeginTransaction();
        change(new MeetingTypeRepository(context, clock));
        typing.Commit();
    }
}
