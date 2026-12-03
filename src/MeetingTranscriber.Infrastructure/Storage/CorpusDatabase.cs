using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public static class CorpusDatabase
{
    public const int BusyTimeoutMilliseconds = 5_000;

    public const string DatabaseName = "corpus.db";

    public const string MigrationsHistoryTable = "schema_migrations";

    // Absolute on purpose: the context reads the corpus root back off the data source.
    public static string PathIn(DirectoryInfo root) => Path.Combine(root.FullName, DatabaseName);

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
            if (context.Database.GetAppliedMigrations().Any() && context.Database.GetPendingMigrations().FirstOrDefault() is { } next)
            {
                BackUp(context, root, next);
            }

            context.Database.Migrate();
        }
        catch
        {
            // Otherwise a failed migration leaves the file held open by a pooled connection.
            context.Dispose();
            ClearPoolsFor(root);
            throw;
        }

        return context;
    }

    // A migration can reshape the corpus beyond undoing, so the database as
    // it was is kept beside it, named after the first migration it had not seen.
    private static void BackUp(CorpusDbContext context, DirectoryInfo root, string next)
    {
        using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root.FullName, $"corpus-before-{next}.db"),
            Pooling = false,
        }.ToString());

        context.Database.OpenConnection();
        try
        {
            ((SqliteConnection)context.Database.GetDbConnection()).BackupDatabase(copy);
        }
        finally
        {
            context.Database.CloseConnection();
        }
    }

    public static void Migrate(DirectoryInfo root)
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
        foreach (var connectionString in new[] { ConnectionStringFor(root, false), ConnectionStringFor(root, true) })
        {
            using var connection = new SqliteConnection(connectionString);
            SqliteConnection.ClearPool(connection);
        }
    }
}
