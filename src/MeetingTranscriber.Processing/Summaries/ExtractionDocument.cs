using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Processing.Summaries;

public sealed record ExtractionDocument(
    string SchemaVersion,
    Guid MeetingId,
    string Abstract,
    string Summary,
    IReadOnlyList<string> Participants,
    IReadOnlyList<ExtractedDecision> Decisions,
    IReadOnlyList<ExtractedAction> Actions,
    IReadOnlyList<ExtractedQuestion> OpenQuestions,
    string? Title = null);

public sealed record ExtractedEvidence(
    int UtteranceOrdinal,
    Duration Start,
    Duration End,
    string SpeakerLabel,
    string QuotedText);

public sealed record ExtractedDecision(string Statement, ExtractedEvidence? Evidence);

public sealed record ExtractedAction(string Statement, DateOnly? DueDate, ExtractedEvidence? Evidence);

public sealed record ExtractedQuestion(string Question, ExtractedEvidence? Evidence);
