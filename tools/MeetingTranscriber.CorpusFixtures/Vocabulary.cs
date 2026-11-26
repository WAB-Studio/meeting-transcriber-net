using System.Text;

namespace MeetingTranscriber.CorpusFixtures;

// The closed list of words a fixture may contain. FNV-1a and not string.GetHashCode, which is
// randomised per process: the same corpus must give the same fixture bytes on every machine.
internal sealed class Vocabulary
{
    private readonly string[] words;

    private Vocabulary(string[] words) => this.words = words;

    public static Vocabulary Load(string path)
    {
        var words = File.ReadAllLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToArray();

        if (words.Length == 0)
        {
            throw new InvalidOperationException($"'{path}' holds no words.");
        }

        return new Vocabulary(words);
    }

    // Collisions are fine: a repeated word must stay repeated, not be reversible.
    public string WordFor(string token) => words[Fnv1a(token.ToLowerInvariant()) % (uint)words.Length];

    private static uint Fnv1a(string value)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            hash = (hash ^ b) * 16777619u;
        }

        return hash;
    }
}
