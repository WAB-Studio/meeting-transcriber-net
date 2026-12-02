using System.Diagnostics;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record RebuildReport(
    int Meetings,
    int Turns,
    IReadOnlyList<string> CouldNotRebuild,
    TimeSpan Elapsed)
{
    public override string ToString() =>
        $"{Meetings} meetings, {Turns} turns, {Elapsed.TotalSeconds:0.00}s"
        + (CouldNotRebuild.Count is 0
            ? string.Empty
            : $"{Environment.NewLine}could not rebuild ({CouldNotRebuild.Count}):{Environment.NewLine}  "
                + string.Join($"{Environment.NewLine}  ", CouldNotRebuild));
}

// Rebuilds every derived artifact and table from the sources, in one transaction.
public static class CorpusRebuild
{
    public static RebuildReport Run(CorpusDbContext context, UtcTimestamp now)
    {
        var clock = Stopwatch.StartNew();
        var meetings = context.Meetings
            .Where(meeting => meeting.LifecycleState == LifecycleState.Active)
            .OrderBy(meeting => meeting.StartedAt)
            .Select(meeting => meeting.Id)
            .ToArray();

        var refused = new List<string>();
        var turns = 0;
        var rebuilt = 0;

        using var rebuild = context.Database.BeginTransaction();

        // A render swaps the turns that citations and assignments hang off; keys are checked at commit.
        context.Database.ExecuteSqlRaw("PRAGMA defer_foreign_keys = ON;");

        foreach (var meeting in meetings)
        {
            try
            {
                MeetingManifest.Write(context, meeting, now);
                turns += MeetingRenderer.Render(context, meeting, now).Turns;
                rebuilt++;
            }
            catch (Exception unrebuilt) when (unrebuilt is not OutOfMemoryException)
            {
                refused.Add($"{meeting}: {Why(unrebuilt)}");
                Discard(context);
            }
        }

        CorpusIntegrity.RebuildSearchIndexes(context);
        rebuild.Commit();

        clock.Stop();
        return new RebuildReport(rebuilt, turns, refused, clock.Elapsed);
    }

    private static void Discard(CorpusDbContext context)
    {
        foreach (var pending in context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added)
            .ToArray())
        {
            pending.State = EntityState.Detached;
        }
    }

    private static string Why(Exception thrown)
    {
        var said = new List<string>();
        for (var cause = thrown; cause is not null; cause = cause.InnerException)
        {
            said.Add(cause.Message);
        }

        return string.Join(" -> ", said);
    }
}

