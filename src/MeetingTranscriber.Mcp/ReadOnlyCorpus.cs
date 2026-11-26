using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Mcp;

// The corpus opened read-only, one context per tool call and never one held open: an agent's
// session lasts hours, and what it reads has to be what is on disk now.
internal static class ReadOnlyCorpus
{
    internal static CorpusDbContext Open(CorpusLocation where)
    {
        var located = where.Resolve();

        if (located.Refusal is { } refusal)
        {
            throw new ToolRefusalException(Describe(refusal, located.Path));
        }

        var folder = located.Folder!;

        // Asked on every call: the first meeting recorded under a running server creates the corpus.
        if (!CorpusDatabase.HoldsACorpus(folder))
        {
            throw new ToolRefusalException(
                $"There is no corpus at '{folder.FullName}' yet, so there is nothing to read. "
                + "Record a meeting in the application first, or point it at the folder where the "
                + "meetings already are.");
        }

        var context = CorpusDatabase.OpenReadOnly(folder);

        try
        {
            var behind = context.Database.GetPendingMigrations().ToArray();

            if (behind.Length > 0)
            {
                throw new ToolRefusalException(
                    $"The corpus at '{folder.FullName}' is {behind.Length} migration(s) behind this "
                    + $"build, the first being '{behind[0]}'. Open the application, which brings a "
                    + "corpus up to date when it opens one, and then ask again.");
            }
        }
        catch
        {
            Close(context);
            throw;
        }

        return context;
    }

    // Dispose only returns the connection to the pool, which keeps corpus.db and its WAL open;
    // clearing this corpus's pool is what lets the user move or back up the folder meanwhile.
    internal static void Close(CorpusDbContext context)
    {
        var folder = context.Root;

        context.Dispose();
        CorpusDatabase.ClearPoolsFor(folder);
    }

    private static string Describe(CorpusRefusal refusal, string path) => refusal switch
    {
        CorpusRefusal.SettingSaysNothingUsable =>
            $"'{path}' is supposed to say where the corpus is and says nothing usable. Open the "
            + "application and say where the meetings are kept.",

        CorpusRefusal.FolderDoesNotAnswer =>
            $"'{path}' does not answer: it is not there, or this user may not read it. A corpus on "
            + "a disk that is not plugged in reads exactly like this.",

        CorpusRefusal.NoCorpusInTheFolder =>
            $"'{path}' is where the corpus is supposed to be and holds none. The usual cause is a "
            + "path that no longer reaches the corpus it used to.",

        CorpusRefusal.GoesWhenThePackageDoes =>
            $"'{path}' would go when the application is uninstalled, so nothing may keep a corpus "
            + "there. Say where the meetings are kept, somewhere outside application data.",

        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
    };
}
