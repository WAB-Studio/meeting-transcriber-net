using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public static class CorpusDatabase
{
    public const int BusyTimeoutMilliseconds = 5_000;

    public const string DatabaseName = "corpus.db";

    public const string MigrationsHistoryTable = "schema_migrations";

    public static string PathIn(DirectoryInfo root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return Path.Combine(root.FullName, DatabaseName);
    }

    public static bool HoldsACorpus(DirectoryInfo root)
    {
        var database = new FileInfo(PathIn(root));

        try
        {
            return database.Exists && database.Length > 0;
        }
        catch (Exception gone) when (gone is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> ConnectionStringsFor(DirectoryInfo root)
    {
        yield return ConnectionStringFor(root, readOnly: false);
        yield return ConnectionStringFor(root, readOnly: true);
    }

    private static string ConnectionStringFor(DirectoryInfo root, bool readOnly) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = PathIn(root),
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
        }.ToString();

    internal static DbContextOptions<CorpusDbContext> OptionsFor(DirectoryInfo root, bool readOnly = false)
    {
        var connectionString = ConnectionStringFor(root, readOnly);

        var options = new DbContextOptionsBuilder<CorpusDbContext>()
            .UseSqlite(connectionString, sqlite => sqlite.MigrationsHistoryTable(MigrationsHistoryTable))
            .AddInterceptors(new CorpusPragmaInterceptor(readOnly));

        if (readOnly)
        {
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        }

        return options.Options;
    }

    public static CorpusDbContext Open(DirectoryInfo root) => new(OptionsFor(root));

    public static CorpusDbContext OpenReadOnly(DirectoryInfo root) => new(OptionsFor(root, readOnly: true));

    public static CorpusDbContext OpenMigrated(DirectoryInfo root)
    {
        var context = Open(root);

        try
        {
            context.Database.Migrate();
        }
        catch
        {
            context.Dispose();
            ClearPoolsFor(root);
            throw;
        }

        return context;
    }

    public static void BringUpToThisBuild(DirectoryInfo root)
    {
        if (!HoldsACorpus(root))
        {
            return;
        }

        OpenMigrated(root).Dispose();
        ClearPoolsFor(root);
    }

    public static void ClearPoolsFor(DirectoryInfo root)
    {
        foreach (var connectionString in ConnectionStringsFor(root))
        {
            using var connection = new SqliteConnection(connectionString);
            SqliteConnection.ClearPool(connection);
        }
    }
}
