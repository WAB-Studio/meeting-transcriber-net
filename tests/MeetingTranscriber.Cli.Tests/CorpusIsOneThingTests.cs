using System.Reflection;

using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Cli.Tests;

/// <summary>
/// A corpus is a database and a folder, and these are what keep it from being two things a caller
/// has to keep pointing at the same place.
/// </summary>
/// <remarks>
/// The suite that walks the whole product is where this lives, because the rule is about every
/// layer at once: the CLI reaches Processing, Infrastructure and Domain, so a signature added in
/// any of them is in reach here.
/// </remarks>
public class CorpusIsOneThingTests
{
    /// <summary>
    /// Every corpus is opened by naming its folder, so the folder is knowable from the corpus and
    /// there is never a second one to disagree with it.
    /// </summary>
    [Fact]
    public void A_corpus_says_which_folder_it_is()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        context.Root.FullName.ShouldBe(corpus.Root.FullName);
        Path.GetDirectoryName(corpus.DatabasePath).ShouldBe(context.Root.FullName);
    }

    /// <summary>
    /// The whole of the claim. Rows written into one corpus while files land in another is not a
    /// bug to be caught at run time here: it is a sentence there is no way to write, because
    /// nothing takes the two halves apart. This is what fails the day something does again.
    /// </summary>
    [Fact]
    public void Nothing_takes_a_corpus_and_a_folder_as_two_things()
    {
        CorpusPairing.WhereACorpusMeetsAFolder([.. Product()]).ShouldBeEmpty();
    }

    /// <summary>Every assembly of the product this suite can reach, and no test assembly.</summary>
    private static IEnumerable<Assembly> Product()
    {
        var reached = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Queue<Assembly>([typeof(Corpus).Assembly]);

        while (pending.Count > 0)
        {
            var assembly = pending.Dequeue();
            foreach (var referenced in assembly.GetReferencedAssemblies()
                .Where(name => name.Name!.StartsWith("MeetingTranscriber.", StringComparison.Ordinal))
                .Where(name => !reached.ContainsKey(name.Name!)))
            {
                var loaded = Assembly.Load(referenced);
                reached[referenced.Name!] = loaded;
                pending.Enqueue(loaded);
            }
        }

        return reached.Values.Prepend(typeof(Corpus).Assembly);
    }
}
