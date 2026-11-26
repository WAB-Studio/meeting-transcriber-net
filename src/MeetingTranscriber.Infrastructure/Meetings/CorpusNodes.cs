using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public static class CorpusNodes
{
    public static IReadOnlyList<Node> All(CorpusDbContext context)
    {
        return context.Nodes
            .AsNoTracking()
            .OrderBy(node => node.Depth)
            .ThenBy(node => node.Name)
            .ThenBy(node => node.Id)
            .ToArray();
    }
}
