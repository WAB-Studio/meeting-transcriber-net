using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record RerenderFailure(Guid Meeting, string Why);

public sealed record RerenderResult(IReadOnlyList<Guid> Rendered, IReadOnlyList<RerenderFailure> NotRendered);

public static class Rerenderer
{
    public static RenderedMeeting OneMeeting(CorpusDbContext context, Guid meetingId, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(context);

        using var own = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        context.Database.ExecuteSqlRaw("PRAGMA defer_foreign_keys = ON;");

        var rendered = MeetingRenderer.Render(context, meetingId, now);

        own?.Commit();
        return rendered;
    }

    public static RerenderResult Each(DirectoryInfo root, IEnumerable<Guid> meetings, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(meetings);

        var rendered = new List<Guid>();
        var refused = new List<RerenderFailure>();

        foreach (var meeting in meetings)
        {
            try
            {
                using var context = CorpusDatabase.Open(root);
                OneMeeting(context, meeting, now);
                rendered.Add(meeting);
            }
            catch (Exception unrendered) when (Absorbable(unrendered))
            {
                refused.Add(new RerenderFailure(meeting, unrendered.Message));
            }
        }

        return new RerenderResult(rendered, refused);
    }

    public static bool Absorbable(Exception thrown) => thrown is not OutOfMemoryException;
}
