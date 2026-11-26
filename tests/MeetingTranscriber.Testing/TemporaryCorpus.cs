using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Testing;

public sealed class TemporaryCorpus : IDisposable
{
    private static readonly Lazy<string> MigratedOnce =
        new(MakeTheMigratedDatabase, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly string directory;

    public TemporaryCorpus()
    {
        directory = Path.Combine(Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
    }

    public DirectoryInfo Root => new(directory);

    public string DatabasePath => CorpusDatabase.PathIn(Root);

    public CorpusDbContext Open() => CorpusDatabase.Open(Root);

    public CorpusDbContext OpenMigrated()
    {
        if (!File.Exists(DatabasePath))
        {
            File.Copy(MigratedOnce.Value, DatabasePath);
        }

        return CorpusDatabase.OpenMigrated(Root);
    }

    private static string MakeTheMigratedDatabase()
    {
        var template = new DirectoryInfo(
            Path.Combine(Path.GetTempPath(), "meeting-transcriber-tests", "template-" + Guid.NewGuid().ToString("n")));
        template.Create();

        using (var context = CorpusDatabase.OpenMigrated(template))
        {
            context.Database.ExecuteSqlRaw("PRAGMA wal_checkpoint(TRUNCATE);");
        }

        CorpusDatabase.ClearPoolsFor(template);

        var log = new FileInfo(CorpusDatabase.PathIn(template) + "-wal");
        if (log.Exists && log.Length > 0)
        {
            throw new InvalidOperationException(
                $"The migrated template still has a write-ahead log at '{log.FullName}', so copying it would copy half a database.");
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                template.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        };

        return CorpusDatabase.PathIn(template);
    }

    public void Dispose()
    {
        CorpusDatabase.ClearPoolsFor(Root);

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
