namespace MeetingTranscriber.Processing.Summaries;

public interface ISummaryProvider
{
    string Name { get; }

    Task<SummaryAvailability> IsAvailableAsync(CancellationToken stopping);

    Task<SummaryProviderAnswer> ExtractAsync(ExtractionRequest request, CancellationToken stopping);

    Task<SummaryProviderAnswer> AskAsync(Question question, CancellationToken stopping);
}

public enum Availability
{
    Answers = 1,

    NotOnThisMachine = 2,

    DoesNotAnswer = 3,
}

public sealed record SummaryAvailability(Availability Is, string? Version, string? Said);

public sealed record ExtractionSchema(string Version, string Document);

public sealed record SummaryCorrection(byte[] PreviousOutput, string Feedback);

public sealed record ExtractionRequest(
    MeetingInput Input, string Instructions, ExtractionSchema Schema, SummaryCorrection? Correction)
{
    public string? Model { get; init; }

    public string? Effort { get; init; }
}

// A short run beside the summary: the instructions and one input, answered as Extracted output.
public sealed record Question(string Instructions, string Input, string Model, string Effort);

public abstract record SummaryProviderAnswer
{
    private SummaryProviderAnswer()
    {
    }

    public sealed record Extracted(byte[] Output, string ProviderVersion, string? Model, string? SessionId)
        : SummaryProviderAnswer;

    public sealed record DidNotAnswer(string Said) : SummaryProviderAnswer;

    public sealed record NotAvailable(string Said) : SummaryProviderAnswer;

    public sealed record MemoryInTheWay(string Said, string File) : SummaryProviderAnswer;
}
