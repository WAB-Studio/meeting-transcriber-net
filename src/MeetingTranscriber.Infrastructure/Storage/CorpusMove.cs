using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Infrastructure.Artifacts;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public enum CorpusMoveRefusal
{
    NotEmpty = 1,

    GoesWhenThePackageDoes,

    InsideTheOther,

    WorkPending,

    ARecordingWaits,
}

public sealed class CorpusMoveRefused(CorpusMoveRefusal refusal)
    : Exception($"The corpus was not moved: {refusal}.")
{
    public CorpusMoveRefusal Refusal { get; } = refusal;
}

public sealed record CorpusMoved(int Files, long Bytes);

public static class CorpusMove
{
    public static CorpusMoved Copy(
        DirectoryInfo from,
        DirectoryInfo to,
        CancellationToken stopping,
        Action? whenWhole = null,
        IReadOnlyList<string>? applicationData = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        EnsureItMayBeCopied(from, to, applicationData ?? CorpusLocation.ApplicationDataOfThisUser());

        try
        {
            var moved = Write(from, to, stopping);

            stopping.ThrowIfCancellationRequested();
            FindEveryFileWhole(to);
            whenWhole?.Invoke();

            return moved;
        }
        catch
        {
            TakeAwayWhatWasWritten(to);
            throw;
        }
    }

    public static Task RemoveTheOldCopyAsync(DirectoryInfo from, DirectoryInfo to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        return Task.Run(() =>
        {
            FindEveryFileWhole(to);

            CorpusDatabase.ClearPoolsFor(from);

            var above = from.Parent
                ?? throw new IOException(
                    $"'{from.FullName}' was not removed: there is nothing above it to move it aside to.");

            var aside = Path.Combine(above.FullName, RecordingFiles.BeingRemovedPrefix + from.Name);

            if (Directory.Exists(aside))
            {
                throw new IOException(
                    $"'{from.FullName}' was not removed: '{aside}' is already there from an earlier removal.");
            }

            Directory.Move(from.FullName, aside);
            Directory.Delete(aside, recursive: true);
        });
    }

    private static void EnsureItMayBeCopied(
        DirectoryInfo from, DirectoryInfo to, IReadOnlyList<string> applicationData)
    {
        if (CorpusLocation.GoesWhenThePackageDoes(to.FullName, applicationData))
        {
            throw new CorpusMoveRefused(CorpusMoveRefusal.GoesWhenThePackageDoes);
        }

        if (!Directory.Exists(to.FullName) || Directory.EnumerateFileSystemEntries(to.FullName).Any())
        {
            throw new CorpusMoveRefused(CorpusMoveRefusal.NotEmpty);
        }

        if (CorpusLocation.IsAtOrUnder(to.FullName, from.FullName))
        {
            throw new CorpusMoveRefused(CorpusMoveRefusal.InsideTheOther);
        }

        if (WorkIsInFlightIn(from))
        {
            throw new CorpusMoveRefused(CorpusMoveRefusal.WorkPending);
        }

        if (ARecordingWaitsIn(from))
        {
            throw new CorpusMoveRefused(CorpusMoveRefusal.ARecordingWaits);
        }
    }

    private static bool WorkIsInFlightIn(DirectoryInfo corpus)
    {
        using var context = CorpusDatabase.OpenReadOnly(corpus);

        try
        {
            return context.ProcessingJobs.Any(
                job => job.State == JobState.Pending || job.State == JobState.Running);
        }
        finally
        {
            CorpusDatabase.ClearPoolsFor(corpus);
        }
    }

    private static bool ARecordingWaitsIn(DirectoryInfo corpus)
    {
        var spool = CorpusFiles.SpoolRootIn(corpus);

        return Directory.Exists(spool.FullName)
            && Directory.EnumerateFileSystemEntries(spool.FullName).Any(
                entry => !Path.GetFileName(entry).StartsWith(
                    RecordingFiles.BeingRemovedPrefix, StringComparison.OrdinalIgnoreCase));
    }

    private static CorpusMoved Write(DirectoryInfo from, DirectoryInfo to, CancellationToken stopping)
    {
        var database = CorpusDatabase.PathIn(to);
        BackUpTheDatabase(from, database);

        var files = 1;
        var bytes = new FileInfo(database).Length;

        foreach (var path in Directory.EnumerateFiles(from.FullName, "*", SearchOption.AllDirectories))
        {
            stopping.ThrowIfCancellationRequested();

            var relative = CorpusFiles.RelativePathOf(from, new FileInfo(path));

            if (LeftBehind(relative))
            {
                continue;
            }

            var destination = CorpusFiles.Locate(to, relative);
            Directory.CreateDirectory(destination.DirectoryName!);

            File.Copy(path, destination.FullName, overwrite: false);
            files++;
            bytes += destination.Length;
        }

        return new CorpusMoved(files, bytes);
    }

    private static bool LeftBehind(string relative) =>
        string.Equals(relative, CorpusDatabase.DatabaseName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(relative, CorpusDatabase.DatabaseName + "-wal", StringComparison.OrdinalIgnoreCase)
        || string.Equals(relative, CorpusDatabase.DatabaseName + "-shm", StringComparison.OrdinalIgnoreCase)
        || CorpusFiles.IsUnfinished(relative)
        || CorpusFiles.IsBeingRemoved(relative);

    private static void BackUpTheDatabase(DirectoryInfo from, string destination)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = CorpusDatabase.PathIn(from),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());

        using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destination,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());

        source.Open();
        copy.Open();
        source.BackupDatabase(copy);
    }

    private static void FindEveryFileWhole(DirectoryInfo corpus)
    {
        try
        {
            using var context = CorpusDatabase.OpenReadOnly(corpus);

            var recorded = context.Artifacts
                .Select(artifact => new { artifact.RelativePath, artifact.ByteSize, artifact.Sha256 })
                .ToList();

            foreach (var row in recorded)
            {
                var file = CorpusFiles.Locate(corpus, row.RelativePath);

                if (!file.Exists)
                {
                    throw new IOException($"'{row.RelativePath}' is not in '{corpus.FullName}'.");
                }

                if (file.Length != row.ByteSize || CorpusFiles.Sha256Of(file) != row.Sha256)
                {
                    throw new IOException(
                        $"'{row.RelativePath}' in '{corpus.FullName}' is not the file the corpus recorded.");
                }
            }
        }
        finally
        {
            CorpusDatabase.ClearPoolsFor(corpus);
        }
    }

    private static void TakeAwayWhatWasWritten(DirectoryInfo to)
    {
        CorpusDatabase.ClearPoolsFor(to);

        foreach (var entry in Directory.EnumerateFileSystemEntries(to.FullName))
        {
            try
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
            catch (Exception stuck) when (stuck is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
