using System.Collections.Frozen;
using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Processing.Summaries;

// The one correction round: what was refused is said back to Claude Code line by line, and a
// statement it was told to remove that comes back cited from another turn is refused again.
public static class ExtractionCorrection
{
    private static readonly FrozenSet<ExtractionCondition> Correctable = new[]
    {
        ExtractionCondition.NotTheSchema,
        ExtractionCondition.SpeakerNotInTheMeeting,
        ExtractionCondition.NoEvidence,
        ExtractionCondition.NoSuchTurn,
        ExtractionCondition.NotTheTurnCited,
        ExtractionCondition.QuoteNotInTheTurn,
    }.ToFrozenSet();

    private static readonly Regex StatementPath =
        new(@"^(?:decisions|actions|open_questions)\[\d+\](?:\.evidence(?:\..+)?)?$", RegexOptions.Compiled);

    private static readonly Regex SectionAndIndex =
        new(@"^(decisions|actions|open_questions)\[(\d+)\]", RegexOptions.Compiled);

    public static bool CanRetry(IReadOnlyList<ExtractionRefusal> refusals) =>
        refusals.Count > 0 && refusals.All(refusal => Correctable.Contains(refusal.Condition));

    public static string Feedback(IReadOnlyList<ExtractionRefusal> refusals) =>
        string.Join('\n', refusals.Select(Line));

    public static IReadOnlyList<ExtractionRefusal> Judge(
        IReadOnlyList<ExtractionRefusal> handedBack, ExtractionDocument? corrected, IReadOnlyList<ExtractionRefusal> found)
    {
        if (corrected is null)
        {
            return found;
        }

        var alreadyRefused = found.Select(refusal => refusal.Path).ToHashSet(StringComparer.Ordinal);
        List<ExtractionRefusal>? broughtBack = null;

        foreach (var refusal in handedBack)
        {
            if (refusal.Statement is not { } removed || !StatementPath.IsMatch(refusal.Path))
            {
                continue;
            }

            foreach (var (path, text) in Matching(corrected, removed))
            {
                if (alreadyRefused.Add(path))
                {
                    (broughtBack ??= []).Add(new ExtractionRefusal(ExtractionCondition.CitedAgainElsewhere, path, text));
                }
            }
        }

        return broughtBack is null ? found : [.. found, .. broughtBack];
    }

    private static IEnumerable<(string Path, string Text)> Matching(ExtractionDocument corrected, string text) =>
        new (string Section, IEnumerable<string> Statements)[]
        {
            ("decisions", corrected.Decisions.Select(decision => decision.Statement)),
            ("actions", corrected.Actions.Select(action => action.Statement)),
            ("open_questions", corrected.OpenQuestions.Select(question => question.Question)),
        }
        .SelectMany(section => section.Statements.Select((statement, index) => (Path: $"{section.Section}[{index}]", Text: statement)))
        .Where(statement => string.Equals(
            ExtractionCheck.EvenOut(statement.Text), ExtractionCheck.EvenOut(text), StringComparison.OrdinalIgnoreCase));

    private static string Line(ExtractionRefusal refusal)
    {
        if (refusal.Condition is ExtractionCondition.NotTheSchema)
        {
            return $"- At {refusal.Path}: this is not in the shape schema.md describes. Fix it.";
        }

        if (refusal.Condition is ExtractionCondition.SpeakerNotInTheMeeting
            && refusal.Path.StartsWith("participants[", StringComparison.Ordinal))
        {
            return $"- At {refusal.Path}: this voice is not in meeting.json. Remove it from participants.";
        }

        var match = SectionAndIndex.Match(refusal.Path);
        var sectionAndIndex = match.Success ? $"{match.Groups[1].Value}[{match.Groups[2].Value}]" : refusal.Path;
        return $"- {sectionAndIndex} \"{refusal.Statement}\": {Why(refusal.Condition)}. Remove this statement.";
    }

    private static string Why(ExtractionCondition condition) => condition switch
    {
        ExtractionCondition.NoEvidence => "it cites nothing",
        ExtractionCondition.NoSuchTurn => "it cites a turn meeting.json does not have",
        ExtractionCondition.SpeakerNotInTheMeeting => "it names a voice meeting.json does not have",
        ExtractionCondition.NotTheTurnCited => "its start_ms or speaker_label is not the cited turn's own",
        _ => "the quoted words are not in the cited turn",
    };
}
