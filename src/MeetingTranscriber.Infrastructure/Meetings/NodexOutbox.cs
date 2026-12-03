using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Nodex;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record NodexEntry(
    UtcTimestamp StartedAt, string? Title, UtcTimestamp? SyncedAt, UtcTimestamp? PendingSince, UtcTimestamp? NextTryAt, string? LastError);

// What marks a meeting's Nodex note as owed. Marking is all a trigger does; the sync writes it later.
public static class NodexOutbox
{
    // A filed summary: the one trigger that brings a meeting into Nodex. Saved by the caller.
    public static void Queue(CorpusDbContext context, Guid meetingId, UtcTimestamp now)
    {
        var note = context.NodexNotes.Find(meetingId);
        if (note is null)
        {
            context.NodexNotes.Add(note = new NodexNote { MeetingId = meetingId });
        }

        note.PendingSince = now;
        note.NextTryAt = null;
        note.Tries = 0;
    }

    // Every meeting with a summary, those summarised before Nodex was set up among them.
    public static int QueueEverySummarised(CorpusDbContext context, UtcTimestamp now)
    {
        var summarised = context.Meetings
            .Where(meeting => meeting.LifecycleState == LifecycleState.Active
                && context.ExtractionRuns.Any(run => run.MeetingId == meeting.Id && run.AcceptedAt != null))
            .Select(meeting => meeting.Id)
            .ToArray();

        foreach (var meeting in summarised)
        {
            Queue(context, meeting, now);
        }

        context.SaveChanges();
        return summarised.Length;
    }

    // Who is who or the filing changed: only meetings already bound for Nodex follow.
    public static void Requeue(CorpusDbContext context, IReadOnlyCollection<Guid> meetings, UtcTimestamp now) =>
        context.NodexNotes
            .Where(note => meetings.Contains(note.MeetingId))
            .ExecuteUpdate(set => set
                .SetProperty(note => note.PendingSince, (UtcTimestamp?)now)
                .SetProperty(note => note.NextTryAt, (UtcTimestamp?)null)
                .SetProperty(note => note.Tries, 0));

    // A note that never went out and owes nothing (its summary is no longer shown) is left out.
    public static NodexEntry[] Entries(CorpusDbContext context) =>
        [.. context.NodexNotes.Where(note => note.PendingSince != null || note.SyncedAt != null).Join(
            context.Meetings,
            note => note.MeetingId,
            meeting => meeting.Id,
            (note, meeting) => new NodexEntry(meeting.StartedAt, meeting.Title, note.SyncedAt, note.PendingSince, note.NextTryAt, note.LastError))];
}
