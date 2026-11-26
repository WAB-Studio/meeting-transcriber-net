using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Processing.Summaries;

public enum SummaryOutcome
{
    Filed = 1,

    DidNotAnswer = 2,

    NotSent = 3,
}

public sealed record SummaryResult(SummaryOutcome Outcome, string? Said, JobFailure? Failure = null, Guid? RunId = null);

// One started summary job. Every ExtractAsync spends Claude Code quota: an answer the check
// refuses is handed back for correction once, and whatever comes back then is filed as it is.
// The job is moved by ExtractionIntake when filed and by the runner otherwise.
public static class SummaryService
{
    public static async Task<SummaryResult> SummariseAsync(
        DirectoryInfo root,
        Guid jobId,
        ISummaryProvider provider,
        TimeProvider clock,
        CancellationToken stopping = default)
    {
        MeetingInput prepared;
        string model;
        string effort;

        // Read and closed before the provider is called: no connection sits open across it.
        using (var context = CorpusDatabase.Open(root))
        {
            try
            {
                prepared = MeetingInput.Prepare(context, context.ProcessingJobs.First(row => row.Id == jobId).MeetingId);
                var settings = new CorpusSettings(context);
                model = WireNames<SummaryModel>.Of(settings.SummaryModel());
                effort = WireNames<SummaryEffort>.Of(settings.SummaryEffort());
            }
            catch (InvalidOperationException exception)
            {
                return new SummaryResult(SummaryOutcome.NotSent, exception.Message, JobFailure.CorpusRefused);
            }
        }

        try
        {
            var request = new ExtractionRequest(
                prepared, ExtractionInstructions.ToExtract, ExtractionInstructions.Schema, null)
            {
                Model = model,
                Effort = effort,
            };
            var answer = await provider.ExtractAsync(request, stopping).ConfigureAwait(false);

            return answer is SummaryProviderAnswer.Extracted extracted
                ? await FileAsync(root, jobId, prepared, model, effort, extracted, provider, clock, stopping).ConfigureAwait(false)
                : NotExtracted(answer);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new SummaryResult(SummaryOutcome.DidNotAnswer, exception.Message);
        }
    }

    private static async Task<SummaryResult> FileAsync(
        DirectoryInfo root,
        Guid jobId,
        MeetingInput prepared,
        string model,
        string effort,
        SummaryProviderAnswer.Extracted extracted,
        ISummaryProvider provider,
        TimeProvider clock,
        CancellationToken stopping)
    {
        var received = Receive(root, jobId, provider, extracted, prepared.Hash, corrects: null, clock);
        if (!received.HandedBack)
        {
            return new SummaryResult(SummaryOutcome.Filed, null, RunId: received.RunId);
        }

        var correctionRequest = new ExtractionRequest(
            prepared,
            ExtractionInstructions.ToCorrect,
            ExtractionInstructions.Schema,
            new SummaryCorrection(extracted.Output, ExtractionCorrection.Feedback(received.Refusals)))
        {
            Model = model,
            Effort = effort,
        };

        var correctionAnswer = await provider.ExtractAsync(correctionRequest, stopping).ConfigureAwait(false);

        if (correctionAnswer is not SummaryProviderAnswer.Extracted corrected)
        {
            return new SummaryResult(SummaryOutcome.DidNotAnswer, NotExtracted(correctionAnswer).Said);
        }

        var filed = Receive(root, jobId, provider, corrected, prepared.Hash, corrects: received.RunId, clock);
        return new SummaryResult(SummaryOutcome.Filed, null, RunId: filed.RunId);
    }

    private static ExtractionIntake.ExtractionReceived Receive(
        DirectoryInfo root,
        Guid jobId,
        ISummaryProvider provider,
        SummaryProviderAnswer.Extracted extracted,
        string inputHash,
        Guid? corrects,
        TimeProvider clock)
    {
        using var context = CorpusDatabase.Open(root);
        var attempt = new ExtractionIntake.ExtractionAttempt(
            jobId,
            provider.Name,
            extracted.ProviderVersion,
            extracted.Model,
            ExtractionInstructions.Version,
            inputHash,
            extracted.Output,
            extracted.SessionId,
            corrects);

        return ExtractionIntake.Receive(
            context, attempt, UtcTimestamp.From(clock.GetUtcNow()), mayBeHandedBack: corrects is null);
    }

    private static SummaryResult NotExtracted(SummaryProviderAnswer answer) => answer switch
    {
        SummaryProviderAnswer.NotAvailable notAvailable =>
            new SummaryResult(SummaryOutcome.NotSent, notAvailable.Said, JobFailure.NoSummariserOnThisMachine),
        SummaryProviderAnswer.MemoryInTheWay inTheWay =>
            new SummaryResult(SummaryOutcome.NotSent, inTheWay.Said, JobFailure.MemoryFileInTheWay),
        _ => new SummaryResult(SummaryOutcome.DidNotAnswer, ((SummaryProviderAnswer.DidNotAnswer)answer).Said),
    };
}
