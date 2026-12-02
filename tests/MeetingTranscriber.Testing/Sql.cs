using System.Data;

using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Testing;

public static class Sql
{
    public static void Execute(CorpusDbContext context, string sql) => context.Database.ExecuteSqlRaw(sql);

    public static object? Scalar(CorpusDbContext context, string sql)
    {
        using var command = Command(context, sql);
        return command.ExecuteScalar();
    }

    public static List<string> Strings(CorpusDbContext context, string sql)
    {
        using var command = Command(context, sql);

        var rows = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    public static List<string> Rows(CorpusDbContext context, string table)
    {
        var columns = Strings(context, $"SELECT name FROM pragma_table_info('{table}') ORDER BY name;");
        var fields = columns.Select(column => $"coalesce(cast(\"{column}\" AS TEXT), '<null>')");
        var row = string.Join(" || '|' || ", fields);

        return Strings(context, $"SELECT {row} AS stored FROM \"{table}\" ORDER BY stored;");
    }

    public static List<string> Tables(CorpusDbContext context) => Strings(
        context,
        """
        SELECT name FROM sqlite_master
        WHERE type = 'table' AND name NOT LIKE 'sqlite\_%' ESCAPE '\' AND name NOT LIKE '%fts%'
        ORDER BY name;
        """);

    private static IDbCommand Command(CorpusDbContext context, string sql)
    {
        var connection = context.Database.GetDbConnection();
        if (connection.State is not ConnectionState.Open)
        {
            context.Database.OpenConnection();
        }

        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }
}
