using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording.Editing;

public sealed record NodeDetails(LabelPath Path, IReadOnlyList<Statement> Said);

public sealed class NodeDetailService : INodeDetailService
{
    public NodeDetails Read(DirectoryInfo root, Guid label, int limit)
    {
        using var context = CorpusDatabase.Open(root);
        var said = CorpusStatements.Under(context, label, limit);
        return new NodeDetails(LabelTree.Read(context).PathTo(label), said);
    }
}
