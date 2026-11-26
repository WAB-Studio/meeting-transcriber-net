using System.Data;
using System.Data.Common;

using MeetingTranscriber.Domain.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MeetingTranscriber.Infrastructure.Storage;

internal static class RawSql
{
    public static List<T> Rows<T>(
        CorpusDbContext context,
        string sql,
        Func<DbDataReader, T> read,
        Action<DbCommand>? bind = null)
    {
        var database = context.Database;
        var connection = database.GetDbConnection();
        var borrowed = connection.State is not ConnectionState.Open;

        if (borrowed)
        {
            database.OpenConnection();
        }

        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = database.CurrentTransaction?.GetDbTransaction();
            bind?.Invoke(command);

            var rows = new List<T>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                rows.Add(read(reader));
            }

            return rows;
        }
        finally
        {
            if (borrowed)
            {
                database.CloseConnection();
            }
        }
    }

    public static void Bind(DbCommand command, string name, string value) => Add(command, name, value);

    public static void Bind(DbCommand command, string name, int value) => Add(command, name, value);

    public static void Bind(DbCommand command, string name, Guid value) => Add(command, name, value);

    public static void Bind(DbCommand command, string name, UtcTimestamp value) =>
        Add(command, name, value.ToStorage());

    private static void Add(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
