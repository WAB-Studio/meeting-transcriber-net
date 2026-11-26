using System.Globalization;
using System.Text;

namespace MeetingTranscriber.Domain.Knowledge;

public static class Spellings
{
    public static string Folded(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var built = new StringBuilder(text.Length);
        foreach (var character in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (char.IsWhiteSpace(character)
                || CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            built.Append(character);
        }

        return built.ToString();
    }

    public static double Resemblance(string a, string b)
    {
        var left = Folded(a);
        var right = Folded(b);
        var longest = Math.Max(left.Length, right.Length);

        return longest is 0 ? 1 : 1 - (double)Distance(left, right) / longest;
    }

    public static bool IsWordCharacter(char character) =>
        char.IsLetterOrDigit(character)
        || character is '_'
        || CharUnicodeInfo.GetUnicodeCategory(character) is UnicodeCategory.NonSpacingMark;

    public static string? TrimToWords(string? selection)
    {
        if (string.IsNullOrEmpty(selection))
        {
            return null;
        }

        var first = 0;

        while (first < selection.Length && !IsWordCharacter(selection[first]))
        {
            first++;
        }

        var last = selection.Length - 1;

        while (last >= first && !IsWordCharacter(selection[last]))
        {
            last--;
        }

        return first > last ? null : selection[first..(last + 1)];
    }

    public static IReadOnlyList<string> WordsOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var words = new List<string>();
        var from = -1;
        for (var index = 0; index <= text.Length; index++)
        {
            var inside = index < text.Length && IsWordCharacter(text[index]);
            if (inside && from < 0)
            {
                from = index;
            }
            else if (!inside && from >= 0)
            {
                words.Add(text[from..index]);
                from = -1;
            }
        }

        return words;
    }

    private static int Distance(string a, string b)
    {
        var rows = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            rows[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            rows[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = a[i - 1] == b[j - 1] ? 0 : 1;
                var best = Math.Min(
                    Math.Min(rows[i - 1, j] + 1, rows[i, j - 1] + 1),
                    rows[i - 1, j - 1] + substitution);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    best = Math.Min(best, rows[i - 2, j - 2] + 1);
                }

                rows[i, j] = best;
            }
        }

        return rows[a.Length, b.Length];
    }
}
