using System.Diagnostics;

using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public sealed class EmittedSql : IDisposable
{
    private const string EntityFramework = "Microsoft.EntityFrameworkCore";

    private readonly Lock guard = new();
    private readonly List<Command> commands = [];
    private readonly Dictionary<Guid, Command> byId = [];
    private readonly List<IDisposable> subscriptions = [];
    private readonly string database;
    private bool stopped;

    private EmittedSql(string database)
    {
        this.database = database;
        Keep(DiagnosticListener.AllListeners.Subscribe(new Listeners(this)));
    }

    public static EmittedSql Over(DirectoryInfo root) =>
        new(Path.GetFullPath(CorpusDatabase.PathIn(root)));

    public void Forget()
    {
        lock (guard)
        {
            commands.Clear();
            byId.Clear();
        }
    }

    public Asked Reading(string table)
    {
        var from = $"FROM \"{table}\"";

        lock (guard)
        {
            var matched = commands.Where(command => command.Sql.Contains(from, StringComparison.Ordinal)).ToList();

            if (matched.Count == 1)
            {
                return new Asked(matched[0].Sql, matched[0].Reads);
            }

            throw new InvalidOperationException(
                $"Expected one command reading {table} and heard {matched.Count} of the "
                + $"{commands.Count} sent to this corpus."
                + (commands.Count == 0
                    ? " Nothing at all was heard: this has to be opened before the corpus is."
                    : string.Concat(matched.Select(command => $"{Environment.NewLine}{command.Sql}"))));
        }
    }

    public void Dispose()
    {
        lock (guard)
        {
            stopped = true;
            subscriptions.ForEach(subscription => subscription.Dispose());
            subscriptions.Clear();
        }
    }

    public sealed record Asked(string Sql, int Reads);

    private sealed class Command(string sql)
    {
        public string Sql { get; } = sql;

        public int Reads { get; set; }
    }

    private void Keep(IDisposable subscription)
    {
        lock (guard)
        {
            if (stopped)
            {
                subscription.Dispose();
                return;
            }

            subscriptions.Add(subscription);
        }
    }

    private bool Mine(string? dataSource) =>
        dataSource is not null
        && string.Equals(Path.GetFullPath(dataSource), database, StringComparison.OrdinalIgnoreCase);

    private void Heard(Guid id, string sql)
    {
        lock (guard)
        {
            var command = new Command(sql);
            commands.Add(command);
            byId[id] = command;
        }
    }

    private void Counted(Guid id, int reads)
    {
        lock (guard)
        {
            if (byId.TryGetValue(id, out var command))
            {
                command.Reads = reads;
            }
        }
    }

    private sealed class Listeners(EmittedSql owner) : IObserver<DiagnosticListener>
    {
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name is EntityFramework)
            {
                owner.Keep(listener.Subscribe(new Events(owner)));
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }

    private sealed class Events(EmittedSql owner) : IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(KeyValuePair<string, object?> value)
        {
            switch (value.Value)
            {
                case CommandExecutedEventData executed
                    when owner.Mine(executed.Command.Connection?.DataSource):
                    owner.Heard(executed.CommandId, executed.Command.CommandText);
                    break;

                case DataReaderDisposingEventData done when owner.Mine(done.Command.Connection?.DataSource):
                    owner.Counted(done.CommandId, done.ReadCount);
                    break;
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }
}
