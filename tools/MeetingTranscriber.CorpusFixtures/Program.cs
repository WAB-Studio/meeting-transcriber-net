using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeetingTranscriber.CorpusFixtures;

// Builds tests/fixtures/deepgram from paid responses in a corpus, which it only ever reads.
internal static class Program
{
    // Which meeting feeds each fixture is a date the user met somebody, so it comes from a file
    // kept beside the corpus and never from this repository.
    private static readonly Recipe[] Recipes =
    [
        new("two-channel-long", Shape.AsRecorded),
        new("two-channel-short", Shape.AsRecorded),

        // Exactly one voice on the microphone: the only shape where a speaker is named unasked.
        new("two-channel-one-voice-me", Shape.AsRecorded),

        // Needs several speakers on channel 0, or the result is not really diarized.
        new("single-track-diarized", Shape.MeetingChannelOnly),
        new("two-channel-silent-me", Shape.SilentUserChannel),
    ];

    private static readonly JsonSerializerOptions Compact = new()
    {
        // Accented text as the provider sent it, not escaped.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private const string Usage = """
        usage: dotnet run --project tools/MeetingTranscriber.CorpusFixtures -- <corpus-directory> <sources.json>

        sources.json says which meeting folder each fixture is built from, and belongs next to the
        corpus rather than in this repository — a folder name is a date and a time the user met
        somebody, which is the same fact the tool normalises inside every response:

          {
            "two-channel-long":         "<folder>",
            "two-channel-short":        "<folder>",
            "two-channel-one-voice-me": "<folder>",
            "single-track-diarized":    "<folder>",
            "two-channel-silent-me":    "<folder>"
          }

        The corpus is only ever read.
        """;

    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var corpus = new DirectoryInfo(args[0]);
        if (!corpus.Exists)
        {
            Console.Error.WriteLine($"There is no corpus at '{corpus.FullName}'.");
            return 1;
        }

        var sources = ReadSources(new FileInfo(args[1]));
        if (sources is null)
        {
            return 1;
        }

        var fixtures = FixtureDirectory();
        var anonymizer = new Anonymizer(Vocabulary.Load(Path.Combine(fixtures.FullName, "vocabulary.txt")));

        foreach (var recipe in Recipes)
        {
            if (!sources.TryGetValue(recipe.Name, out var folder) || string.IsNullOrWhiteSpace(folder))
            {
                Console.Error.WriteLine($"'{args[1]}' does not say which meeting '{recipe.Name}' is built from.");
                return 1;
            }

            var source = new FileInfo(Path.Combine(corpus.FullName, folder, "deepgram.json"));
            if (!source.Exists)
            {
                Console.Error.WriteLine($"'{recipe.Name}' names a meeting this corpus does not have.");
                return 1;
            }

            var response = Read(source);
            Reshape(response, recipe.Shape);
            anonymizer.Scrub(response);

            var target = Path.Combine(fixtures.FullName, recipe.Name + ".json");
            File.WriteAllText(target, JsonSerializer.Serialize(response, Compact), new UTF8Encoding(false));
            Console.WriteLine($"{recipe.Name,-24} {Describe(response)}");
        }

        return 0;
    }

    private static Dictionary<string, string>? ReadSources(FileInfo file)
    {
        if (!file.Exists)
        {
            Console.Error.WriteLine($"There is no source list at '{file.FullName}'.");
            return null;
        }

        try
        {
            using var stream = file.OpenRead();
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        }
        catch (JsonException exception)
        {
            Console.Error.WriteLine($"'{file.FullName}' is not a fixture source list: {exception.Message}");
            return null;
        }
    }

    private static JsonObject Read(FileInfo source)
    {
        using var stream = source.OpenRead();
        return JsonNode.Parse(stream)?.AsObject()
            ?? throw new InvalidOperationException($"'{source.FullName}' is not a Deepgram response.");
    }

    private static void Reshape(JsonObject response, Shape shape)
    {
        if (shape is Shape.AsRecorded)
        {
            return;
        }

        var results = response["results"]!.AsObject();
        var channels = results["channels"]!.AsArray();

        if (shape is Shape.MeetingChannelOnly)
        {
            // A single-track response: one channel and no cross-channel paragraphs.
            for (var index = channels.Count - 1; index > 0; index--)
            {
                channels.RemoveAt(index);
            }

            response["metadata"]!["channels"] = 1;
            results.Remove("paragraphs");
        }

        if (shape is Shape.SilentUserChannel)
        {
            var silent = channels[1]!["alternatives"]!.AsArray()[0]!.AsObject();
            silent["transcript"] = string.Empty;
            silent["confidence"] = 0;
            silent["words"] = new JsonArray();
            silent.Remove("paragraphs");

            var paragraphs = results["paragraphs"]!.AsObject();
            Drop(paragraphs["paragraphs"]!.AsArray(), paragraph => Channel(paragraph) != 0);
            paragraphs["transcript"] = string.Join(
                "\n\n",
                paragraphs["transcript"]!.GetValue<string>()
                    .Split("\n\n")
                    .Where(block => !block.TrimStart('\n').StartsWith("Channel 1:", StringComparison.Ordinal)));
        }

        Drop(results["utterances"]!.AsArray(), utterance => Channel(utterance) != 0);
    }

    private static void Drop(JsonArray array, Func<JsonNode?, bool> unwanted)
    {
        for (var index = array.Count - 1; index >= 0; index--)
        {
            if (unwanted(array[index]))
            {
                array.RemoveAt(index);
            }
        }
    }

    private static int? Channel(JsonNode? node) => node?["channel"]?.GetValue<int>();

    private static string Describe(JsonObject response)
    {
        var results = response["results"]!.AsObject();
        var words = results["channels"]!.AsArray()
            .Select(channel => channel!["alternatives"]!.AsArray()[0]!["words"]!.AsArray().Count);

        return $"{response["metadata"]!["duration"]} s, "
            + $"channels [{string.Join(", ", words)}] words, "
            + $"{results["utterances"]!.AsArray().Count} utterances";
    }

    // Found from this source file, not the working directory the tool happens to run in.
    private static DirectoryInfo FixtureDirectory([CallerFilePath] string thisFile = "") => new(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "tests", "fixtures", "deepgram")));

    private enum Shape
    {
        AsRecorded,
        MeetingChannelOnly,
        SilentUserChannel,
    }

    private sealed record Recipe(string Name, Shape Shape);
}
