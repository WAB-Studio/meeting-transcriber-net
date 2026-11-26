namespace MeetingTranscriber.Domain.Knowledge;

public sealed record TurnText(Guid Meeting, string Text);

public sealed record WrittenForm(string Text, int Times, int Meetings, double Resemblance);

public sealed record WordAsHeard(string Written, double Confidence);

public sealed record HeardWord(string Word, int Times, double MeanConfidence);

public sealed record SuspectWord(
    string Word, int Times, double MeanConfidence, string LooksLike, int LooksLikeTimes);

public static class MisspelledWords
{
    public const double CloseEnough = 0.6;

    public const int ShortestWord = 4;

    public const double DoubtfulBelow = 0.70;

    public const int AtLeast = 3;

    public const int FarMoreOften = 5;

    public const double Alike = 0.75;

    public static IReadOnlyList<WrittenForm> LikeTyped(string typed, IEnumerable<TurnText> turns)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(turns);

        var typedWords = Spellings.WordsOf(typed);
        var k = typedWords.Count;
        if (k is 0)
        {
            return [];
        }

        var asTyped = string.Join(' ', typedWords.Select(word => word.ToLowerInvariant()));
        var counted = new Dictionary<string, (int Times, HashSet<Guid> Meetings)>(StringComparer.Ordinal);

        foreach (var turn in turns)
        {
            var words = Spellings.WordsOf(turn.Text)
                .Select(word => word.ToLowerInvariant())
                .ToArray();

            var exact = new Dictionary<int, double>();
            for (var start = 0; start + k <= words.Length; start++)
            {
                exact[start] = Spellings.Resemblance(typed, string.Join(' ', words[start..(start + k)]));
            }

            for (var length = Math.Max(1, k - 1); length <= k + 1; length++)
            {
                for (var start = 0; start + length <= words.Length; start++)
                {
                    var form = string.Join(' ', words[start..(start + length)]);
                    if (form == asTyped)
                    {
                        continue;
                    }

                    var resemblance = Spellings.Resemblance(typed, form);
                    if (resemblance < CloseEnough)
                    {
                        continue;
                    }

                    if (length != k
                        && exact.Any(run => run.Key > start - k && run.Key < start + length
                            && run.Value >= resemblance))
                    {
                        continue;
                    }

                    var seen = counted.TryGetValue(form, out var existing)
                        ? existing
                        : (Times: 0, Meetings: new HashSet<Guid>());
                    seen.Meetings.Add(turn.Meeting);
                    counted[form] = (seen.Times + 1, seen.Meetings);
                }
            }
        }

        return
        [
            .. counted
                .Select(form => new WrittenForm(
                    form.Key, form.Value.Times, form.Value.Meetings.Count, Spellings.Resemblance(typed, form.Key)))
                .OrderByDescending(form => form.Resemblance)
                .ThenByDescending(form => form.Times)
                .ThenBy(form => form.Text, StringComparer.Ordinal),
        ];
    }

    public static IReadOnlyList<HeardWord> Tally(IEnumerable<WordAsHeard> heard)
    {
        ArgumentNullException.ThrowIfNull(heard);

        return
        [
            .. heard
                .SelectMany(word => Spellings.WordsOf(word.Written)
                    .Select(piece => (Word: piece.ToLowerInvariant(), word.Confidence)))
                .GroupBy(piece => piece.Word, StringComparer.Ordinal)
                .Select(group => new HeardWord(group.Key, group.Count(), group.Average(piece => piece.Confidence)))
                .OrderBy(word => word.Word, StringComparer.Ordinal),
        ];
    }

    public static IReadOnlyList<SuspectWord> Unprompted(
        IEnumerable<HeardWord> heard, IEnumerable<string> alreadyAnswered)
    {
        ArgumentNullException.ThrowIfNull(heard);
        ArgumentNullException.ThrowIfNull(alreadyAnswered);

        var words = heard.ToList();
        var corrected = alreadyAnswered
            .Select(wrong => wrong.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

        var suspects = new List<SuspectWord>();
        foreach (var word in words)
        {
            if (Spellings.Folded(word.Word).Length < ShortestWord
                || word.MeanConfidence >= DoubtfulBelow
                || word.Times < AtLeast
                || corrected.Contains(word.Word))
            {
                continue;
            }

            var lookalike = words
                .Where(other => other.Word != word.Word && other.Times >= FarMoreOften * word.Times)
                .Select(other => (Other: other, Resemblance: Spellings.Resemblance(word.Word, other.Word)))
                .Where(candidate => candidate.Resemblance >= Alike)
                .OrderByDescending(candidate => candidate.Other.Times)
                .ThenByDescending(candidate => candidate.Resemblance)
                .ThenBy(candidate => candidate.Other.Word, StringComparer.Ordinal)
                .Select(candidate => candidate.Other)
                .FirstOrDefault();

            if (lookalike is not null)
            {
                suspects.Add(new SuspectWord(
                    word.Word, word.Times, word.MeanConfidence, lookalike.Word, lookalike.Times));
            }
        }

        return
        [
            .. suspects
                .OrderByDescending(suspect => suspect.Times)
                .ThenBy(suspect => suspect.Word, StringComparer.Ordinal),
        ];
    }

    public static IReadOnlyList<SuspectWord> HeardIn(
        IEnumerable<SuspectWord> suspects, IEnumerable<HeardWord> thisMeeting)
    {
        ArgumentNullException.ThrowIfNull(suspects);
        ArgumentNullException.ThrowIfNull(thisMeeting);

        var here = thisMeeting.ToDictionary(word => word.Word, word => word.Times, StringComparer.Ordinal);

        return
        [
            .. suspects
                .Where(suspect => here.ContainsKey(suspect.Word))
                .OrderByDescending(suspect => here[suspect.Word])
                .ThenBy(suspect => suspect.Word, StringComparer.Ordinal),
        ];
    }
}
