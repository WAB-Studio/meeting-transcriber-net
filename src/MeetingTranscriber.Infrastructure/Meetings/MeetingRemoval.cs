using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public enum MeetingPart
{
    Whole = 1,

    Audio = 2,

    Transcript = 3,
}

public enum RemovalRefusal
{
    WorkIsUnderWay = 1,

    ARecordingOfItIsWaiting = 2,

    NothingToRemove = 3,

    TheOtherHalfIsGone = 4,
}

public sealed class MeetingRemoval(CorpusDbContext context, UtcTimestamp at)
{
    public const string RemovingSuffix = ".removing";

    public const string RemovingFolderPrefix = ".removing-";

    private static readonly Regex RefusedResponse = new(
        @"^deepgram\.refused\.(?<run>[0-9a-f]{32})\.json$",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1));

    private static readonly ArtifactKind[] TranscriptKinds =
    [
        ArtifactKind.DeepgramResponse,
        ArtifactKind.Extraction,
        ArtifactKind.Transcript,
        ArtifactKind.Utterances,
        ArtifactKind.Summary,
    ];

    public RemovalRefusal? WhyNot(Guid meetingId, MeetingPart part)
    {
        if (part is not MeetingPart.Whole)
        {
            var hasAudio = HasAudio(meetingId);
            var hasTranscript = HasTranscript(meetingId);
            var (has, other) = part is MeetingPart.Audio ? (hasAudio, hasTranscript) : (hasTranscript, hasAudio);

            if (!has)
            {
                return RemovalRefusal.NothingToRemove;
            }

            if (!other)
            {
                return RemovalRefusal.TheOtherHalfIsGone;
            }
        }

        // A job stopped on a person is a charge that may already have happened, which a deletion
        // must never hide; queued, running and retrying jobs are the runner's.
        var unsettled = context.ProcessingJobs.AsNoTracking().Any(job =>
            job.MeetingId == meetingId
            && (job.State == JobState.Pending
                || job.State == JobState.Running
                || job.State == JobState.AwaitingUser
                || job.State == JobState.FailedRetryable));

        if (unsettled)
        {
            return RemovalRefusal.WorkIsUnderWay;
        }

        return Exists(CorpusFiles.SpoolFolderFor(context.Root, meetingId))
            ? RemovalRefusal.ARecordingOfItIsWaiting
            : null;
    }

    public void Remove(Guid meetingId, MeetingPart part)
    {
        if (part is MeetingPart.Whole)
        {
            RemoveTheMeeting(meetingId);
            return;
        }

        RemoveAPart(meetingId, part);
    }

    public void Archive(Guid meetingId) => Mark(meetingId, at);

    public void PutBack(Guid meetingId) => Mark(meetingId, null);

    public static IReadOnlyList<string> FinishIn(DirectoryInfo root)
    {
        var left = new List<string>();

        try
        {
            if (!CorpusDatabase.HoldsACorpus(root))
            {
                return left;
            }

            using var corpus = CorpusDatabase.Open(root);
            var removal = new MeetingRemoval(corpus, UtcTimestamp.From(DateTimeOffset.UtcNow));

            removal.FinishTheMeetingsOnTheirWayOut(left);
            removal.FinishTheFoldersNobodyHolds(left);
            removal.FinishTheFiles(left);
        }
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            left.Add(unreadable.Message);
        }

        return left;
    }

    private bool HasAudio(Guid meetingId) =>
        context.Artifacts.AsNoTracking().Any(artifact =>
            artifact.MeetingId == meetingId && artifact.Kind == ArtifactKind.Audio);

    private bool HasTranscript(Guid meetingId) =>
        context.Artifacts.AsNoTracking()
            .Where(artifact => artifact.MeetingId == meetingId)
            .Select(artifact => artifact.Kind)
            .AsEnumerable()
            .Any(kind => TranscriptKinds.Contains(kind))
        || context.Utterances.AsNoTracking().Any(turn => turn.MeetingId == meetingId);

    private void Mark(Guid meetingId, UtcTimestamp? archivedAt) =>
        context.Meetings
            .Where(meeting => meeting.Id == meetingId && meeting.LifecycleState == LifecycleState.Active)
            .ExecuteUpdate(set => set
                .SetProperty(meeting => meeting.ArchivedAt, archivedAt)
                .SetProperty(meeting => meeting.UpdatedAt, at));

    private void Refuse(Guid meetingId, MeetingPart part)
    {
        if (WhyNot(meetingId, part) is { } why)
        {
            throw new MeetingStageException($"Meeting {meetingId} cannot be deleted ({part}): {why}.");
        }
    }

    private void RemoveTheMeeting(Guid meetingId)
    {
        using (var write = context.Database.BeginTransaction())
        {
            Refuse(meetingId, MeetingPart.Whole);

            context.Meetings
                .Where(meeting => meeting.Id == meetingId)
                .ExecuteUpdate(set => set
                    .SetProperty(meeting => meeting.LifecycleState, LifecycleState.Deleting)
                    .SetProperty(meeting => meeting.DeletedAt, (UtcTimestamp?)at)
                    .SetProperty(meeting => meeting.UpdatedAt, at));

            write.Commit();
        }

        try
        {
            MoveTheFolderAside(meetingId);
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            // Both columns go back together (ck_meetings_deleted_at). If even that fails the row stays
            // `deleting` and the next launch finishes what the person confirmed.
            try
            {
                context.Meetings
                    .Where(meeting => meeting.Id == meetingId)
                    .ExecuteUpdate(set => set
                        .SetProperty(meeting => meeting.LifecycleState, LifecycleState.Active)
                        .SetProperty(meeting => meeting.DeletedAt, (UtcTimestamp?)null));
            }
            catch (Exception notPutBack) when (notPutBack is Microsoft.Data.Sqlite.SqliteException)
            {
            }

            throw;
        }

        DeleteTheRowsOfTheMeeting(meetingId);
        Erase(AsideFolder(meetingId));
    }

    private void RemoveAPart(Guid meetingId, MeetingPart part)
    {
        using var write = context.Database.BeginTransaction();

        Refuse(meetingId, part);

        var filed = context.Artifacts.AsNoTracking()
            .Where(artifact => artifact.MeetingId == meetingId)
            .Select(artifact => new { artifact.Id, artifact.Kind, artifact.RelativePath })
            .AsEnumerable()
            .Where(artifact => part is MeetingPart.Audio
                ? artifact.Kind is ArtifactKind.Audio
                : TranscriptKinds.Contains(artifact.Kind))
            .ToList();

        var files = filed
            .Select(artifact => CorpusFiles.Locate(context.Root, artifact.RelativePath))
            .ToList();

        if (part is MeetingPart.Transcript)
        {
            files.AddRange(RefusedResponsesOf(meetingId));
        }

        var aside = new List<(FileInfo Was, FileInfo Now)>();

        try
        {
            foreach (var file in files.Where(file => file.Exists))
            {
                var moved = new FileInfo(file.FullName + RemovingSuffix);
                File.Move(file.FullName, moved.FullName);
                aside.Add((file, moved));
            }

            if (part is MeetingPart.Audio)
            {
                DeleteTheRowsOfTheAudio(meetingId, filed.Select(artifact => artifact.Id).ToArray());
            }
            else
            {
                DeleteTheRowsOfTheTranscript(meetingId, filed.Select(artifact => artifact.Id).ToArray());
            }

            write.Commit();
        }
        catch
        {
            PutBackWhatWasMovedAside(aside);
            throw;
        }

        foreach (var (_, now) in aside)
        {
            Erase(now);
        }
    }

    private void DeleteTheRowsOfTheAudio(Guid meetingId, Guid[] artifacts)
    {
        context.Artifacts.Where(artifact => artifacts.Contains(artifact.Id)).ExecuteDelete();
        context.Meetings
            .Where(meeting => meeting.Id == meetingId)
            .ExecuteUpdate(set => set
                .SetProperty(meeting => meeting.AudioRemovedAt, (UtcTimestamp?)at)
                .SetProperty(meeting => meeting.UpdatedAt, at));
    }

    private void DeleteTheRowsOfTheTranscript(Guid meetingId, Guid[] artifacts)
    {
        context.Decisions.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.ActionItems.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.OpenQuestions.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.ExtractionRuns.Where(run => run.MeetingId == meetingId).ExecuteDelete();
        context.Summaries.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.TurnSources.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.Utterances.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.TranscriptionRuns.Where(run => run.MeetingId == meetingId).ExecuteDelete();
        context.Artifacts.Where(artifact => artifacts.Contains(artifact.Id)).ExecuteDelete();
        context.ProcessingJobs.Where(job => job.MeetingId == meetingId).ExecuteDelete();
    }

    private void DeleteTheRowsOfTheMeeting(Guid meetingId)
    {
        using var write = context.Database.BeginTransaction();

        // The schema sets these null rather than cascading, so they would outlive the meeting.
        context.AuditEvents.Where(row => row.MeetingId == meetingId).ExecuteDelete();
        context.Meetings.Where(meeting => meeting.Id == meetingId).ExecuteDelete();

        write.Commit();
    }

    private IEnumerable<FileInfo> RefusedResponsesOf(Guid meetingId)
    {
        var folder = new DirectoryInfo(Path.Combine(context.Root.FullName, CorpusFiles.Meetings, meetingId.ToString()));

        return folder.Exists
            ? folder.EnumerateFiles().Where(file => RefusedResponse.IsMatch(file.Name))
            : [];
    }

    private DirectoryInfo AsideFolder(Guid meetingId) =>
        new(Path.Combine(context.Root.FullName, CorpusFiles.Meetings, RemovingFolderPrefix + meetingId));

    private void MoveTheFolderAside(Guid meetingId)
    {
        var folder = new DirectoryInfo(Path.Combine(context.Root.FullName, CorpusFiles.Meetings, meetingId.ToString()));

        if (Exists(folder))
        {
            Directory.Move(folder.FullName, AsideFolder(meetingId).FullName);
        }
    }

    private static bool Exists(DirectoryInfo folder)
    {
        folder.Refresh();
        return folder.Exists;
    }

    private static void PutBackWhatWasMovedAside(List<(FileInfo Was, FileInfo Now)> aside)
    {
        foreach (var (was, now) in aside)
        {
            try
            {
                File.Move(now.FullName, was.FullName);
            }
            catch (Exception stillHeld) when (stillHeld is IOException or UnauthorizedAccessException)
            {
                // Whatever stays renamed is put back by the next launch's FinishIn.
            }
        }
    }

    private static void Erase(FileSystemInfo aside)
    {
        try
        {
            if (aside is DirectoryInfo)
            {
                Directory.Delete(aside.FullName, recursive: true);
            }
            else
            {
                File.Delete(aside.FullName);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void FinishTheMeetingsOnTheirWayOut(List<string> left)
    {
        var deleting = context.Meetings.AsNoTracking()
            .Where(meeting => meeting.LifecycleState == LifecycleState.Deleting)
            .Select(meeting => meeting.Id)
            .ToList();

        foreach (var meetingId in deleting)
        {
            try
            {
                MoveTheFolderAside(meetingId);
                DeleteTheRowsOfTheMeeting(meetingId);
                Erase(AsideFolder(meetingId));
            }
            catch (Exception refused) when (refused is not OutOfMemoryException)
            {
                left.Add($"{meetingId}: {refused.Message}");
            }
        }
    }

    private void FinishTheFoldersNobodyHolds(List<string> left)
    {
        var meetings = new DirectoryInfo(Path.Combine(context.Root.FullName, CorpusFiles.Meetings));

        if (!meetings.Exists)
        {
            return;
        }

        foreach (var folder in meetings.EnumerateDirectories(RemovingFolderPrefix + "*"))
        {
            try
            {
                if (!Guid.TryParse(folder.Name[RemovingFolderPrefix.Length..], out var meetingId)
                    || context.Meetings.AsNoTracking().Any(meeting => meeting.Id == meetingId))
                {
                    left.Add($"{folder.Name}: it is not the folder of a meeting that is gone.");
                    continue;
                }

                Erase(folder);
            }
            catch (Exception refused) when (refused is not OutOfMemoryException)
            {
                left.Add($"{folder.Name}: {refused.Message}");
            }
        }
    }

    private void FinishTheFiles(List<string> left)
    {
        var meetings = new DirectoryInfo(Path.Combine(context.Root.FullName, CorpusFiles.Meetings));

        if (!meetings.Exists)
        {
            return;
        }

        foreach (var aside in meetings.EnumerateFiles("*" + RemovingSuffix, SearchOption.AllDirectories)
            .Where(file => !file.FullName.Contains(RemovingFolderPrefix, StringComparison.OrdinalIgnoreCase))
            .ToList())
        {
            try
            {
                FinishTheFile(aside, left);
            }
            catch (Exception refused) when (refused is not OutOfMemoryException)
            {
                left.Add($"{aside.FullName}: {refused.Message}");
            }
        }
    }

    // A file renamed aside by a part removal that crashed: deleted if its rows are gone (the removal
    // committed), put back if they are not. The write transaction waits out a removal in progress,
    // whose renamed files would otherwise read as committed.
    private void FinishTheFile(FileInfo aside, List<string> left)
    {
        using var deciding = context.Database.BeginTransaction();

        var stored = CorpusFiles.RelativePathOf(context.Root, aside)[..^RemovingSuffix.Length];
        var parts = stored.Split('/');

        if (parts.Length < 3
            || !Guid.TryParse(parts[1], out var meetingId)
            || !context.Meetings.AsNoTracking().Any(meeting => meeting.Id == meetingId))
        {
            left.Add($"{aside.FullName}: it is not a file of a meeting this corpus holds.");
            return;
        }

        var committed = RefusedResponse.Match(Path.GetFileName(stored)) is { Success: true } refused
            ? !context.TranscriptionRuns.AsNoTracking().Any(run => run.Id == Guid.ParseExact(refused.Groups["run"].Value, "N"))
            : !context.Artifacts.AsNoTracking().Any(artifact =>
                artifact.MeetingId == meetingId && artifact.RelativePath == stored);

        if (committed)
        {
            File.Delete(aside.FullName);
            return;
        }

        var was = CorpusFiles.Locate(context.Root, stored);

        if (was.Exists)
        {
            left.Add($"{aside.FullName}: its name is taken, so it was not put back.");
            return;
        }

        File.Move(aside.FullName, was.FullName);
    }
}
