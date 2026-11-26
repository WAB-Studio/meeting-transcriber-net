using System.Collections.Frozen;
using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Processing.Summaries;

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

    public static bool MayBeHandedBack(IReadOnlyList<ExtractionRefusal> refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);

        return refusals.Count > 0 && refusals.All(refusal => Correctable.Contains(refusal.Condition));
    }

    public static string WhatWasWrong(IReadOnlyList<ExtractionRefusal> refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);

        return string.Join('\n', refusals.Select(Line));
    }

    public static IReadOnlyList<ExtractionRefusal> Judge(
        IReadOnlyList<ExtractionRefusal> handedBack, ExtractionDocument? corrected, IReadOnlyList<ExtractionRefusal> found)
    {
        ArgumentNullException.ThrowIfNull(handedBack);
        ArgumentNullException.ThrowIfNull(found);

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
                if (!alreadyRefused.Add(path))
                {
                    continue;
                }

                (broughtBack ??= []).Add(new ExtractionRefusal(ExtractionCondition.CitedAgainElsewhere, path, text));
            }
        }

        return broughtBack is null ? found : [.. found, .. broughtBack];
    }

    private static IEnumerable<(string Path, string Text)> Matching(ExtractionDocument corrected, string text)
    {
        for (var index = 0; index < corrected.Decisions.Count; index++)
        {
            var statement = corrected.Decisions[index].Statement;
            if (SameStatement(statement, text))
            {
                yield return ($"decisions[{index}]", statement);
            }
        }

        for (var index = 0; index < corrected.Actions.Count; index++)
        {
            var statement = corrected.Actions[index].Statement;
            if (SameStatement(statement, text))
            {
                yield return ($"actions[{index}]", statement);
            }
        }

        for (var index = 0; index < corrected.OpenQuestions.Count; index++)
        {
            var question = corrected.OpenQuestions[index].Question;
            if (SameStatement(question, text))
            {
                yield return ($"open_questions[{index}]", question);
            }
        }
    }

    private static bool SameStatement(string one, string other) =>
        string.Equals(ExtractionCheck.EvenOut(one), ExtractionCheck.EvenOut(other), StringComparison.OrdinalIgnoreCase);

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

        return StatementLine(refusal);
    }

    private static string StatementLine(ExtractionRefusal refusal)
    {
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
        ExtractionCondition.QuoteNotInTheTurn => "the quoted words are not in the cited turn",
        _ => throw new ArgumentOutOfRangeException(
            nameof(condition), condition, "No line for a condition that is never handed back."),
    };
}
