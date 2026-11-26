using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Processing.Summaries;

public static class ExtractionCheck
{
    public sealed record ExtractionVerdict(ExtractionDocument? Accepted, IReadOnlyList<ExtractionRefusal> Refusals)
    {
        public bool IsAccepted => Accepted is not null;
    }

    public static ExtractionVerdict Of(ReadOnlySpan<byte> output, string inputHashSent, MeetingInput prepared)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputHashSent);
        ArgumentNullException.ThrowIfNull(prepared);

        var read = ExtractionReader.Read(output);
        if (read.Refusals.Count > 0)
        {
            return new ExtractionVerdict(null, read.Refusals);
        }

        var document = read.Document!;
        var refusals = new List<ExtractionRefusal>();

        if (!string.Equals(inputHashSent, prepared.Hash, StringComparison.Ordinal))
        {
            refusals.Add(new ExtractionRefusal(ExtractionCondition.InputNotAsPrepared, "$", null));
        }

        if (document.MeetingId != prepared.MeetingId)
        {
            refusals.Add(new ExtractionRefusal(ExtractionCondition.AnotherMeeting, "meeting_id", null));
        }

        var speakers = prepared.Turns.Select(turn => turn.SpeakerLabel).ToHashSet(StringComparer.Ordinal);

        var turnsByOrdinal = prepared.Turns.ToDictionary(turn => turn.Ordinal);

        for (var index = 0; index < document.Participants.Count; index++)
        {
            if (!speakers.Contains(document.Participants[index]))
            {
                refusals.Add(new ExtractionRefusal(
                    ExtractionCondition.SpeakerNotInTheMeeting, $"participants[{index}]", null));
            }
        }

        CheckStatements(
            document.Decisions, "decisions", decision => decision.Statement, decision => decision.Evidence,
            speakers, turnsByOrdinal, refusals);
        CheckStatements(
            document.Actions, "actions", action => action.Statement, action => action.Evidence,
            speakers, turnsByOrdinal, refusals);
        CheckStatements(
            document.OpenQuestions, "open_questions", question => question.Question, question => question.Evidence,
            speakers, turnsByOrdinal, refusals);

        return refusals.Count == 0
            ? new ExtractionVerdict(document, [])
            : new ExtractionVerdict(null, refusals);
    }

    private static void CheckStatements<T>(
        IReadOnlyList<T> items,
        string section,
        Func<T, string> textOf,
        Func<T, ExtractedEvidence?> evidenceOf,
        IReadOnlySet<string> speakers,
        IReadOnlyDictionary<int, Turn> turnsByOrdinal,
        List<ExtractionRefusal> refusals)
    {
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var text = textOf(item);
            var evidence = evidenceOf(item);
            var itemPath = $"{section}[{index}]";

            if (evidence is null)
            {
                refusals.Add(new ExtractionRefusal(ExtractionCondition.NoEvidence, itemPath, text));
                continue;
            }

            if (!turnsByOrdinal.TryGetValue(evidence.UtteranceOrdinal, out var turn))
            {
                refusals.Add(new ExtractionRefusal(
                    ExtractionCondition.NoSuchTurn, $"{itemPath}.evidence.utterance_ordinal", text));
                continue;
            }

            if (!speakers.Contains(evidence.SpeakerLabel))
            {
                refusals.Add(new ExtractionRefusal(
                    ExtractionCondition.SpeakerNotInTheMeeting, $"{itemPath}.evidence.speaker_label", text));
                continue;
            }

            if (evidence.Start != turn.Start)
            {
                refusals.Add(new ExtractionRefusal(
                    ExtractionCondition.NotTheTurnCited, $"{itemPath}.evidence.start_ms", text));
                continue;
            }

            if (!string.Equals(evidence.SpeakerLabel, turn.SpeakerLabel, StringComparison.Ordinal))
            {
                refusals.Add(new ExtractionRefusal(
                    ExtractionCondition.NotTheTurnCited, $"{itemPath}.evidence.speaker_label", text));
                continue;
            }

            if (!QuoteBelongsToTurn(evidence.QuotedText, turn.Text))
            {
                refusals.Add(new ExtractionRefusal(
                    ExtractionCondition.QuoteNotInTheTurn, $"{itemPath}.evidence.quoted_text", text));
            }
        }
    }

    private static bool QuoteBelongsToTurn(string quote, string turnText)
    {
        var evened = EvenOut(quote);
        return evened.Length > 0 && EvenOut(turnText).Contains(evened, StringComparison.Ordinal);
    }

    internal static string EvenOut(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
