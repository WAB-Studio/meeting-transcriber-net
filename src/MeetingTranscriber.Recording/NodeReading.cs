using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording;

public sealed record NodeRead(NodePath Path, IReadOnlyList<Statement> Said);

public sealed class NodeReading(TimeProvider clock)
{
    public NodeRead Read(DirectoryInfo root, Guid node, int limit)
    {
        using var context = CorpusDatabase.Open(root);
        return new NodeRead(new MeetingClassificationRepository(context, clock).PathTo(node), CorpusStatements.Under(context, node, limit));
    }
}
