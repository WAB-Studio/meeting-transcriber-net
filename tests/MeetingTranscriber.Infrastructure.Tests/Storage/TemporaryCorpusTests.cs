using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class TemporaryCorpusTests
{
    [Fact]
    public void Closing_a_corpus_leaves_another_corpus_the_connection_it_had_pooled()
    {
        using var other = new TemporaryCorpus();
        object pooled;

        using (var context = other.OpenMigrated())
        {
            pooled = HandleOf(context);
        }

        using (var closing = new TemporaryCorpus())
        {
            using var context = closing.OpenMigrated();
        }

        using var reopened = other.Open();
        HandleOf(reopened).ShouldBeSameAs(pooled);
    }

    [Fact]
    public void A_closed_corpus_leaves_nothing_of_itself_on_disk()
    {
        var corpus = new TemporaryCorpus();
        var root = corpus.Root;

        using (var context = corpus.OpenMigrated())
        {
            context.Database.OpenConnection();
        }

        using (var reading = CorpusDatabase.OpenReadOnly(root))
        {
            reading.Database.OpenConnection();
        }

        corpus.Dispose();

        Directory.Exists(root.FullName).ShouldBeFalse();
    }

    private static object HandleOf(CorpusDbContext context)
    {
        context.Database.OpenConnection();

        var connection = (SqliteConnection)context.Database.GetDbConnection();
        return connection.Handle.ShouldNotBeNull();
    }
}
