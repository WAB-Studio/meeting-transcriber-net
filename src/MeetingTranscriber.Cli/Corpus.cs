using System.CommandLine;

using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Cli;

// The corpus a command was pointed at. The directory is always given, never guessed, and only
// Migrate creates one: a wrong path answered with an empty corpus would read as success.
public sealed class Corpus(DirectoryInfo root)
{
    public const string Option = "--corpus";

    public DirectoryInfo Root { get; } = root;

    public string DatabasePath => CorpusDatabase.PathIn(Root);

    public static Option<DirectoryInfo> Given() => new(Option)
    {
        Description = "the folder the corpus is in",
        Required = true,
    };

    // A command that reads nothing but the corpus it is pointed at.
    public static Command Over(string name, string description, Func<Corpus, TextWriter, ExitCode> run)
    {
        var given = Given();
        return new Command(name, description) { given }
            .Does((parsed, output) => run(new Corpus(parsed.GetRequiredValue(given)), output));
    }

    // Read-only and allowed to be behind, so `status` can say why everything else refuses.
    public CorpusDbContext Inspect() => CorpusDatabase.OpenReadOnly(Existing());

    public CorpusDbContext Read() => Current(CorpusDatabase.OpenReadOnly(Existing()));

    public CorpusDbContext Write() => Current(CorpusDatabase.Open(Existing()));

    public CorpusDbContext Migrate() => NamingTheFile(() =>
    {
        Root.Create();

        // An interrupted create leaves an empty corpus.db, which SQLite refuses to put into WAL.
        var file = new FileInfo(DatabasePath);
        if (file.Exists && file.Length == 0)
        {
            File.Delete(file.FullName);
        }

        return CorpusDatabase.OpenMigrated(Root);
    });

    // The first query anything makes, so it is where a file that is not a database shows up.
    public IReadOnlyList<string> Pending(CorpusDbContext context) => NamingTheFile(() =>
    {
        try
        {
            return context.Database.GetPendingMigrations().ToArray();
        }
        catch
        {
            context.Dispose();
            throw;
        }
    });

    private DirectoryInfo Existing()
    {
        var file = new FileInfo(DatabasePath);
        if (!file.Exists)
        {
            throw new CommandException(
                $"There is no {CorpusDatabase.DatabaseName} in '{Root.FullName}'. 'migrate' makes one there.");
        }

        if (file.Length == 0)
        {
            throw new CommandException(
                $"The {CorpusDatabase.DatabaseName} in '{Root.FullName}' is empty: nothing was ever written into "
                + "it. 'migrate' makes one there.");
        }

        return Root;
    }

    private CorpusDbContext Current(CorpusDbContext context)
    {
        var pending = Pending(context);
        if (pending.Count == 0)
        {
            return context;
        }

        context.Dispose();
        throw new CommandException(
            $"This corpus is {pending.Count} migration(s) behind this build, the first being "
            + $"'{pending[0]}'. 'migrate' brings it up.");
    }

    // SQLite's message never says which file; this adds it.
    private T NamingTheFile<T>(Func<T> ask)
    {
        try
        {
            return ask();
        }
        catch (SqliteException refused)
        {
            throw new CommandException(
                $"'{DatabasePath}' did not open as a corpus: {refused.Message.TrimEnd()} A file that "
                + "is not a database and a corpus this user may not write to both arrive here.");
        }
    }
}
