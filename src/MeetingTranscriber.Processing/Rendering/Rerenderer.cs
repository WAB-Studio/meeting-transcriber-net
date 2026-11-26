using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record RerenderFailure(Guid Meeting, string Why);

public sealed record RerenderResult(IReadOnlyList<Guid> Rendered, IReadOnlyList<RerenderFailure> NotRendered);

public static class Rerenderer
{
    // Runs inside the caller's transaction: a render swaps the turns that citations and speaker
    // assignments hang off, so foreign keys are checked at commit rather than mid-swap.
    public static RenderedMeeting RenderMeeting(CorpusDbContext context, Guid meetingId, UtcTimestamp now)
    {
        context.Database.ExecuteSqlRaw("PRAGMA defer_foreign_keys = ON;");
        return MeetingRenderer.Render(context, meetingId, now);
    }

    public static RerenderResult Each(DirectoryInfo root, IEnumerable<Guid> meetings, UtcTimestamp now)
    {
        var rendered = new List<Guid>();
        var refused = new List<RerenderFailure>();

        foreach (var meeting in meetings)
        {
            try
            {
                using var context = CorpusDatabase.Open(root);
                using var transaction = context.Database.BeginTransaction();
                RenderMeeting(context, meeting, now);
                transaction.Commit();
                rendered.Add(meeting);
            }
            catch (Exception unrendered) when (unrendered is not OutOfMemoryException)
            {
                refused.Add(new RerenderFailure(meeting, unrendered.Message));
            }
        }

        return new RerenderResult(rendered, refused);
    }
}
