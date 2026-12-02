using System.Data.Common;

using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MeetingTranscriber.Infrastructure.Storage;

internal sealed class CorpusPragmaInterceptor(bool readOnly) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        Apply(connection);
        base.ConnectionOpened(connection, eventData);
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Apply(connection);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken).ConfigureAwait(false);
    }

    private void Apply(DbConnection connection)
    {
        // SQLite leaves foreign keys off per connection; without this no FK in the schema holds.
        Execute(connection, "PRAGMA foreign_keys = ON;");
        Execute(connection, $"PRAGMA busy_timeout = {CorpusDatabase.BusyTimeoutMilliseconds};");

        if (!readOnly)
        {
            // WAL lets the UI and the MCP server read while a job writes.
            Execute(connection, "PRAGMA journal_mode = WAL;");
        }
    }

    private static void Execute(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
