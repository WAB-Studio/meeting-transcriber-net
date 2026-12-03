using System.Text;

namespace MeetingTranscriber.Processing.Nodex;

// The one place a meeting's names become Nodex's: titles, folders, tags and links.
public static class NodexNames
{
    public const int Longest = 120;

    private static readonly char[] Forbidden = ['/', '\\', ':', '*', '?', '"', '<', '>', '|', '#', '^', '[', ']'];

    private static readonly HashSet<string> Reserved =
    [
        "CON", "PRN", "AUX", "NUL",
        .. Enumerable.Range(1, 9).SelectMany(digit => new[] { $"COM{digit}", $"LPT{digit}" }),
    ];

    public static string Clean(string text, int longest = Longest)
    {
        var spaced = new string([.. text.Select(letter => Forbidden.Contains(letter) || char.IsControl(letter) ? ' ' : letter)]);
        var kept = string.Join(' ', spaced.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimStart('.').TrimStart();

        if (kept.Length > longest)
        {
            kept = kept[..longest].TrimEnd();
        }

        return Reserved.Contains(kept.ToUpperInvariant()) ? $"{kept}_" : kept;
    }

    // The path of the meeting's deepest label; Nodex folders go three deep, as labels do.
    public static string? Folder(IReadOnlyList<IReadOnlyList<string>> labels) =>
        labels.MaxBy(path => path.Count) is { } deepest
            && string.Join('/', deepest.Select(name => Clean(name)).Where(name => name.Length > 0)) is { Length: > 0 } folder
            ? folder
            : null;

    // Each project path as a nested tag, #techsed/corresur, then each type as a tag of its own, #demo.
    public static IReadOnlyList<string> Tags(IReadOnlyList<IReadOnlyList<string>> labels, IReadOnlyList<string> types) =>
    [
        .. labels
            .Select(path => string.Join('/', path.Select(Tag).Where(tag => tag.Length > 0)))
            .Concat(types.Select(Tag))
            .Where(tag => tag.Length > 0)
            .Distinct()
            .Select(tag => $"#{tag}"),
    ];

    public static string Link(string name) => $"[[{Clean(name)}]]";

    private static string Tag(string name)
    {
        var tag = new StringBuilder();
        foreach (var letter in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(letter) || letter is '-' or '_')
            {
                tag.Append(letter);
            }
            else if (char.IsWhiteSpace(letter) && tag.Length > 0 && tag[^1] != '-')
            {
                tag.Append('-');
            }
        }

        return tag.ToString().TrimEnd('-');
    }
}
