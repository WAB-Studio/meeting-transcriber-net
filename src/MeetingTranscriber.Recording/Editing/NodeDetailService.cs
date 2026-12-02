using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording.Editing;

public sealed record NodeDetails(NodePath Path, IReadOnlyList<Statement> Said);

public sealed class NodeDetailService(TimeProvider clock) : INodeDetailService
{
    public NodeDetails Read(DirectoryInfo root, Guid node, int limit)
    {
        using var context = CorpusDatabase.Open(root);
        return new NodeDetails(new MeetingClassificationRepository(context, clock).PathTo(node), CorpusStatements.Under(context, node, limit));
    }
}
