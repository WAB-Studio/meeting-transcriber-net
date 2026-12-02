using System.Text;

namespace MeetingTranscriber.Processing.Nodex;

// The one place a meeting's names become Nodex's: titles, folders, tags and links. The filing is
// organization > initiative > topic today; nested tags of the same shape replace it later.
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

    // The deepest place the meeting is filed under; Nodex folders go three deep, as the filing does.
    public static string? Folder(IReadOnlyList<IReadOnlyList<string>> filed) =>
        filed.MaxBy(path => path.Count) is { } deepest
            && string.Join('/', deepest.Select(name => Clean(name)).Where(name => name.Length > 0)) is { Length: > 0 } folder
            ? folder
            : null;

    public static IReadOnlyList<string> Tags(IReadOnlyList<IReadOnlyList<string>> filed) =>
    [
        .. filed
            .Select(path => string.Join('/', path.Select(Tag).Where(tag => tag.Length > 0)))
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
