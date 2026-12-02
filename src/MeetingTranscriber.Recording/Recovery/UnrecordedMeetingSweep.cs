using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording.Recovery;

// A press writes the meeting row, its folder and the folder's claim before any device opens, so a
// refused microphone or a crash while opening leaves a meeting of nothing. A launch takes those
// away: a folder UnfinishedRecordings does not call a recording, then its row.
// The folder goes first: a press claiming it meanwhile holds a mark that makes the delete throw,
// and the worst outcome left is a row nothing looks at again, never a recording lost. The row is
// decided again inside its own write transaction, because it holds what somebody may just have typed.
public static class UnrecordedMeetingSweep
{
    // Returns what it left and why, one line per folder; nobody waits on a launch, so nothing throws.
    public static IReadOnlyList<string> SweepIn(DirectoryInfo root)
    {
        var left = new List<string>();

        try
        {
            var spool = CorpusFiles.SpoolRootIn(root);
            spool.Refresh();

            // A root with no corpus is a machine that never recorded; none is made here.
            if (!spool.Exists || !CorpusDatabase.HoldsACorpus(root))
            {
                return [];
            }

            using var corpus = CorpusDatabase.Open(root);

            var recordings = UnfinishedRecordings.In(spool)
                .Select(recording => recording.Folder.FullName)
                .ToHashSet(CorpusFiles.PathComparer);

            foreach (var folder in spool.EnumerateDirectories()
                .OrderBy(folder => folder.Name, StringComparer.Ordinal)
                .Where(folder => !recordings.Contains(folder.FullName)))
            {
                try
                {
                    if (Sweep(corpus, folder) is { } why)
                    {
                        left.Add($"{folder.Name}: {why}");
                    }
                }
                catch (Exception refused) when (refused is not OutOfMemoryException)
                {
                    left.Add($"{folder.Name}: {refused.Message}");
                }
            }
        }
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            left.Add(unreadable.Message);
        }

        return left;
    }

    private static string? Sweep(CorpusDbContext corpus, DirectoryInfo folder)
    {
        if (UnfinishedRecordings.FindRecordingEvidence(folder) is { } said)
        {
            return $"{said}.";
        }

        if (!Guid.TryParse(folder.Name, out var named))
        {
            return "it is not named after a meeting.";
        }

        var meeting = corpus.Meetings.FirstOrDefault(row => row.Id == named);
        if (meeting is not null && WhatCameOf(corpus, meeting) is { } what)
        {
            return what;
        }

        UnfinishedRecordings.EraseUnrecorded(folder);

        return meeting is not null && RemoveUnusedRow(corpus, meeting) is { } outlived
            ? $"{outlived} That happened while the sweep was running, so the meeting stays and the "
                + "empty folder it had does not."
            : null;
    }

    // The transaction is taken after the folder is gone, not across the delete: holding SQLite's
    // only write lock over disk I/O would refuse every other writer past busy_timeout.
    private static string? RemoveUnusedRow(CorpusDbContext corpus, Meeting meeting)
    {
        using var removing = corpus.Database.BeginTransaction();

        corpus.Entry(meeting).Reload();

        if (WhatCameOf(corpus, meeting) is { } wrote)
        {
            return wrote;
        }

        try
        {
            corpus.Meetings.Remove(meeting);
            corpus.SaveChanges();
        }
        catch
        {
            // The sweep carries on over this context: a delete left tracked would ride along in
            // the next folder's save.
            corpus.Entry(meeting).State = EntityState.Detached;
            throw;
        }

        removing.Commit();
        return null;
    }

    // A row as pressing record left it: no length, nothing typed on it, still active, and no
    // artifact. Removing it cascades, and artifacts point at files some of which were paid for.
    private static string? WhatCameOf(CorpusDbContext corpus, Meeting meeting)
    {
        if (meeting.Duration is not null)
        {
            return "it is a meeting that was recorded and saved.";
        }

        if (meeting.Title is not null || meeting.Context is not null)
        {
            return "somebody wrote on it.";
        }

        if (meeting.LifecycleState != LifecycleState.Active)
        {
            return "somebody has already decided what happens to it.";
        }

        var id = meeting.Id;
        return corpus.Artifacts.Any(row => row.MeetingId == id) ? "the corpus holds a file of it." : null;
    }
}
