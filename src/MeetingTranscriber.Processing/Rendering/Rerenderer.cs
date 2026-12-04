using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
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

    // A correction kept to a label reaches the meetings under it, so a meeting whose label paths change
    // is rendered again while any such correction exists (checked first: a delete cascades them away).
    // In the same transaction, so a render that fails leaves the labels as they were. A deleted meeting
    // keeps its rows but not its files, so only active ones are rendered.
    public static void Relabel(
        DirectoryInfo root, TimeProvider clock, Func<CorpusDbContext, LabelRepository, IReadOnlyCollection<Guid>> change)
    {
        using var context = CorpusDatabase.Open(root);
        using var relabelling = context.Database.BeginTransaction();

        var scoped = context.TerminologyCorrections.Any(correction => correction.LabelId != null);
        var meetings = change(context, new LabelRepository(context, clock));

        if (scoped)
        {
            var now = UtcTimestamp.From(clock.GetUtcNow());
            var transcribed = context.Artifacts
                .Where(artifact => artifact.Kind == ArtifactKind.Transcript && meetings.Contains(artifact.MeetingId))
                .Where(artifact => context.Meetings.Any(meeting => meeting.Id == artifact.MeetingId && meeting.LifecycleState == LifecycleState.Active))
                .Select(artifact => artifact.MeetingId)
                .Distinct()
                .ToArray();

            foreach (var meeting in transcribed)
            {
                RenderMeeting(context, meeting, now);
            }
        }

        relabelling.Commit();
    }
}
