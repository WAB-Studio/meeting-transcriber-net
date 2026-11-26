using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record NotRenderedAgain(Guid Meeting, string Why);

public sealed record RenderedAgain(IReadOnlyList<Guid> Rendered, IReadOnlyList<NotRenderedAgain> NotRendered);

public static class RenderingAgain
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

    public static RenderedAgain Each(DirectoryInfo root, IEnumerable<Guid> meetings, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(meetings);

        var rendered = new List<Guid>();
        var refused = new List<NotRenderedAgain>();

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
                refused.Add(new NotRenderedAgain(meeting, unrendered.Message));
            }
        }

        return new RenderedAgain(rendered, refused);
    }

    public static bool Absorbable(Exception thrown) => thrown is not OutOfMemoryException;
}
