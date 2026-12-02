using System.Globalization;
using System.IO;

namespace MeetingTranscriber.UiProbe;

// The command line's verbs. Sleep holds a screen that changes by the second (wait returns on the
// first match); Kill reaches what a crash leaves; Key exists because Type sets a value without a
// key going down, so a control that commits on Enter could not be committed otherwise.
public enum Verb
{
    See,
    Press,
    Type,
    Key,
    Choose,
    Wait,
    Sleep,
    Kill,
    Hover,
    Drag,
    Select,
    Size,
}

// One instruction as written on the command line. Public so UiProbe.Tests can hold the grammar
// through Read, which opens no window.
public sealed record Instruction(Verb Verb, string Subject, string Detail)
{
    private static readonly Dictionary<Verb, int> Arity = new()
    {
        [Verb.See] = 1,
        [Verb.Press] = 1,
        [Verb.Type] = 2,
        [Verb.Key] = 2,
        [Verb.Choose] = 2,
        [Verb.Wait] = 1,
        [Verb.Sleep] = 1,
        [Verb.Kill] = 0,
        [Verb.Hover] = 1,
        [Verb.Drag] = 2,
        [Verb.Select] = 2,
        [Verb.Size] = 1,
    };

    private const int FurthestDrag = 4000;

    private const int SmallestWindow = 200;

    private const int LargestWindow = 8000;

    // A closed table: a typo is refused rather than sent as nothing and reported done. Space checks
    // the focused radio row; up and down move focus without checking (measured 2026-10-01).
    private static readonly Dictionary<string, ushort> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = 0x0D,
        ["escape"] = 0x1B,
        ["tab"] = 0x09,
        ["space"] = 0x20,
        ["up"] = 0x26,
        ["down"] = 0x28,
    };

    // A meeting held to look at a recorder is minutes, so anything longer is a typo.
    private static readonly TimeSpan LongestSleep = TimeSpan.FromMinutes(20);

    // Every argument is checked here, so a mistake is refused before minutes of real recording.
    public static IReadOnlyList<Instruction> Read(IReadOnlyList<string> words)
    {
        var script = new List<Instruction>();

        var at = 0;
        while (at < words.Count)
        {
            var verb = ParseVerb(words[at]);
            var takes = Arity[verb];
            if (words.Count - at - 1 < takes)
            {
                throw new ProbeException($"\"{words[at]}\" wants {takes} word(s) after it and the script ends there.");
            }

            switch (verb)
            {
                case Verb.Sleep:
                    _ = Seconds(words[at + 1]);
                    break;
                case Verb.See:
                    _ = SeeName(words[at + 1]);
                    break;
                case Verb.Key:
                    _ = KeyCode(words[at + 2]);
                    break;
                case Verb.Drag:
                    _ = Offset(words[at + 2]);
                    break;
                case Verb.Size:
                    _ = Dimensions(words[at + 1]);
                    break;
                case Verb.Kill when at + 1 < words.Count:
                    throw new ProbeException(
                        "\"kill\" ends the application, so nothing after it can be done to a screen: "
                        + $"\"{words[at + 1]}\" follows it. Put kill last, and read what it left "
                        + "behind with a second run.");
            }

            script.Add(new Instruction(
                verb,
                takes >= 1 ? words[at + 1] : string.Empty,
                takes == 2 ? words[at + 2] : string.Empty));

            at += takes + 1;
        }

        return script;
    }

    // Bounds read off the number: TryParse takes "Infinity", which TimeSpan.FromSeconds throws on.
    internal static TimeSpan Seconds(string word) =>
        double.TryParse(word, CultureInfo.InvariantCulture, out var seconds)
        && seconds >= 0
        && seconds <= LongestSleep.TotalSeconds
            ? TimeSpan.FromSeconds(seconds)
            : throw new ProbeException(
                $"\"{word}\" is not a number of seconds between 0 and "
                + $"{LongestSleep.TotalSeconds:0} to hold a screen for.");

    internal static (int Dx, int Dy) Offset(string word)
    {
        var parts = word.Split(',');

        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var dx)
            && int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var dy)
            && Math.Abs(dx) <= FurthestDrag
            && Math.Abs(dy) <= FurthestDrag
                ? (dx, dy)
                : throw new ProbeException(
                    $"\"{word}\" is not how far to drag. Write two whole numbers of pixels, "
                    + $"each between -{FurthestDrag} and {FurthestDrag}, like 120,0.");
    }

    internal static (int Width, int Height) Dimensions(string word)
    {
        var parts = word.Split('x', 'X');

        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height)
            && width is >= SmallestWindow and <= LargestWindow
            && height is >= SmallestWindow and <= LargestWindow
                ? (width, height)
                : throw new ProbeException(
                    $"\"{word}\" is not a window size. Write width and height in pixels, each "
                    + $"between {SmallestWindow} and {LargestWindow}, like 1100x700.");
    }

    // Shared with Session.Key so the server, which has no script, refuses the same way.
    internal static ushort KeyCode(string word) =>
        Keys.TryGetValue(word, out var key)
            ? key
            : throw new ProbeException($"\"{word}\" is not a key this probe sends. It is one of: {string.Join(", ", Keys.Keys)}.");

    // Becomes <name>.tree.txt and <name>.png, so a path in it would write outside --out.
    internal static string SeeName(string name) =>
        name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name is not ("." or "..")
            ? name
            : throw new ProbeException($"\"{name}\" is not a name a pair of files can be called.");

    private static Verb ParseVerb(string word)
    {
        // Enum.TryParse also takes the numbers behind the names.
        if (word.Length > 0
            && !char.IsAsciiDigit(word[0])
            && Enum.TryParse<Verb>(word, ignoreCase: true, out var verb)
            && Arity.ContainsKey(verb))
        {
            return verb;
        }

        throw new ProbeException(
            $"\"{word}\" is not something a probe does. It is one of: "
            + $"{string.Join(", ", Arity.Keys.Select(one => one.ToString().ToLowerInvariant()))}.");
    }

    public override string ToString() =>
        Verb.ToString().ToLowerInvariant()
        + (Subject.Length > 0 ? $" {Subject}" : string.Empty)
        + (Detail.Length > 0 ? $" {Detail}" : string.Empty);
}
