using System.Text;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Meetings.Terminology;

namespace MeetingTranscriber.Processing.Rendering;

// Corrections are applied when rendering and never written into deepgram.json. Longest wrong text
// first, then the narrowest scope: the meeting, then the deepest label, then everywhere.
public static class Terminology
{
    public static string Apply(
        string text,
        IEnumerable<TerminologyCorrection> corrections,
        IReadOnlyDictionary<Guid, int>? labelDepths = null) =>
        ApplyMarked(text, corrections, labelDepths).Text;

    public static MarkedText ApplyMarked(
        string text,
        IEnumerable<TerminologyCorrection> corrections,
        IReadOnlyDictionary<Guid, int>? labelDepths = null)
    {
        int Place(TerminologyCorrection correction) => PlaceOf(correction, labelDepths);

        var ordered = corrections
            .Where(correction => !string.IsNullOrEmpty(correction.WrongText))
            .OrderByDescending(correction => correction.WrongText.Length)
            .ThenBy(Place)
            .ThenBy(correction => correction.WrongText, StringComparer.Ordinal)
            .ThenBy(correction => correction.Id);

        IReadOnlyList<CorrectionMark> marks = [];
        foreach (var correction in ordered)
        {
            (text, marks) = Replace(text, marks, correction.WrongText, correction.CorrectText, correction.MatchMode);
        }

        return new MarkedText(text, marks);
    }

    private static int PlaceOf(TerminologyCorrection correction, IReadOnlyDictionary<Guid, int>? labelDepths)
    {
        if (correction.MeetingId is not null)
        {
            return 0;
        }

        if (correction.LabelId is not { } label)
        {
            return int.MaxValue;
        }

        var depth = labelDepths is not null && labelDepths.TryGetValue(label, out var known) ? known : 0;
        return 1 + Math.Max(0, Label.MaxDepth - depth);
    }

    public static bool Reaches(string text, TerminologyCorrection correction)
    {
        if (string.IsNullOrEmpty(correction.WrongText))
        {
            return false;
        }

        var comparison = correction.MatchMode is TerminologyMatchMode.IgnoreCase
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var read = 0;
        while (read < text.Length)
        {
            var found = text.IndexOf(correction.WrongText, read, comparison);
            if (found < 0)
            {
                return false;
            }

            if (IsWholeWord(text, found, correction.WrongText.Length))
            {
                return true;
            }

            read = found + correction.WrongText.Length;
        }

        return false;
    }

    private static (string Text, IReadOnlyList<CorrectionMark> Marks) Replace(
        string text,
        IReadOnlyList<CorrectionMark> marks,
        string wrong,
        string right,
        TerminologyMatchMode mode)
    {
        var comparison = mode is TerminologyMatchMode.IgnoreCase
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var changes = new List<(int Start, int End)>();
        var read = 0;
        while (read < text.Length)
        {
            var found = text.IndexOf(wrong, read, comparison);
            if (found < 0)
            {
                break;
            }

            if (IsWholeWord(text, found, wrong.Length)
                && !string.Equals(text.Substring(found, wrong.Length), right, StringComparison.Ordinal))
            {
                changes.Add((found, found + wrong.Length));
            }

            read = found + wrong.Length;
        }

        if (changes.Count == 0)
        {
            return (text, marks);
        }

        var items = changes
            .Select(change => (change.Start, change.End, Mark: (CorrectionMark?)null))
            .Concat(marks.Select(mark => (mark.Start, End: mark.Start + mark.Length, Mark: (CorrectionMark?)mark)))
            .OrderBy(item => item.Start)
            .ThenBy(item => item.Mark is null ? 1 : 0)
            .ToList();

        var built = new StringBuilder(text.Length);
        var made = new List<CorrectionMark>();
        var copied = 0;
        var index = 0;
        while (index < items.Count)
        {
            var first = items[index];
            var from = first.Start;
            var to = first.End;
            var cluster = new List<(int Start, int End, CorrectionMark? Mark)> { first };
            index++;

            while (index < items.Count && items[index].Start < to)
            {
                cluster.Add(items[index]);
                to = Math.Max(to, items[index].End);
                index++;
            }

            built.Append(text, copied, from - copied);
            var start = built.Length;

            if (cluster.All(item => item.Mark is not null))
            {
                built.Append(text, from, to - from);
                made.Add(cluster[0].Mark! with { Start = start });
                copied = to;
                continue;
            }

            var at = from;
            foreach (var change in cluster.Where(item => item.Mark is null))
            {
                built.Append(text, at, change.Start - at);
                built.Append(right);
                at = change.End;
            }

            built.Append(text, at, to - at);

            var before = new StringBuilder();
            var seen = from;
            foreach (var item in cluster.Where(item => item.Mark is not null))
            {
                before.Append(text, seen, item.Start - seen);
                before.Append(item.Mark!.Before);
                seen = item.End;
            }

            before.Append(text, seen, to - seen);

            var after = built.ToString(start, built.Length - start);
            if (!string.Equals(before.ToString(), after, StringComparison.Ordinal))
            {
                made.Add(new CorrectionMark(start, after.Length, before.ToString(), after));
            }

            copied = to;
        }

        built.Append(text, copied, text.Length - copied);
        return (built.ToString(), made);
    }

    private static bool IsWholeWord(string text, int at, int length) =>
        Boundary(text, at - 1, text[at])
        && Boundary(text, at + length, text[at + length - 1]);

    private static bool Boundary(string text, int index, char inside) =>
        !Spellings.IsWordCharacter(inside)
        || index < 0
        || index >= text.Length
        || !Spellings.IsWordCharacter(text[index]);
}
