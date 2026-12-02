using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed class NodeRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public Node Root(NodeKind kind, string name)
    {
        MustBeFreeBeside(null, name, itself: null);

        var node = Node.Root(Guid.NewGuid(), kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    public Node Under(Node parent, NodeKind kind, string name)
    {
        MustBeFreeBeside(parent.Id, name, itself: null);

        var node = Node.Under(Guid.NewGuid(), parent, kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    public Node? Rename(Node node, string name)
    {
        if (context.Nodes.Find(node.Id) is not { } stored)
        {
            return null;
        }

        MustBeFreeBeside(stored.ParentId, name, itself: stored.Id);

        stored.Name = name;
        stored.UpdatedAt = Now;
        context.SaveChanges();

        // A node names every path under it, so a meeting filed below it is filed differently too.
        var under = new HashSet<Guid> { stored.Id };
        for (var depth = stored.Depth; depth < Node.MaxDepth; depth++)
        {
            under.UnionWith(context.Nodes.Where(node => node.ParentId != null && under.Contains(node.ParentId.Value)).Select(node => node.Id).ToArray());
        }

        NodexOutbox.Requeue(
            context,
            context.MeetingNodes.Where(link => under.Contains(link.NodeId)).Select(link => link.MeetingId).Distinct().ToArray(),
            stored.UpdatedAt);
        return stored;
    }

    private void MustBeFreeBeside(Guid? parentId, string name, Guid? itself)
    {
        var mine = itself ?? Guid.Empty;

        var beside = parentId is { } under
            ? context.Nodes.Where(other => other.ParentId == under)
            : context.Nodes.Where(other => other.ParentId == null);

        if (beside.Any(other => other.Name == name && other.Id != mine))
        {
            throw new ClassificationException(
                parentId is null
                    ? $"There is already something called '{name}' at the top of the tree."
                    : $"There is already something called '{name}' in the same place.");
        }
    }
}
