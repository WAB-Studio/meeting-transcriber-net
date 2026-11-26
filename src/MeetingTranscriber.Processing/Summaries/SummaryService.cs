using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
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

public static class SummaryService
{
    public static async Task<SummaryResult> SummariseAsync(
        DirectoryInfo root,
        Guid jobId,
        ISummaryProvider provider,
        TimeProvider clock,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(clock);

        MeetingInput prepared;
        string model;
        string effort;
        using (var context = CorpusDatabase.Open(root))
        {
            var job = context.ProcessingJobs.FirstOrDefault(row => row.Id == jobId);
            if (job is null || job.Kind != JobKind.Extract || job.State != JobState.Running)
            {
                throw new InvalidOperationException(
                    $"Job {jobId} is not a summary that has been started, so nothing is sent for it.");
            }

            try
            {
                prepared = MeetingInput.Prepare(context, job.MeetingId);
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
            new SummaryCorrection(extracted.Output, ExtractionCorrection.WhatWasWrong(received.Refusals)))
        {
            Model = model,
            Effort = effort,
        };

        var correctionAnswer = await provider.ExtractAsync(correctionRequest, stopping).ConfigureAwait(false);

        if (correctionAnswer is not SummaryProviderAnswer.Extracted corrected)
        {
            var said = correctionAnswer switch
            {
                SummaryProviderAnswer.DidNotAnswer didNotAnswer => didNotAnswer.Said,
                SummaryProviderAnswer.NotAvailable notAvailable => notAvailable.Said,
                SummaryProviderAnswer.MemoryInTheWay inTheWay => inTheWay.Said,
                _ => throw new ArgumentOutOfRangeException(
                    nameof(correctionAnswer), correctionAnswer, "Extracted is filed above, not mapped here."),
            };

            return new SummaryResult(SummaryOutcome.DidNotAnswer, said);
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
        SummaryProviderAnswer.DidNotAnswer didNotAnswer => new SummaryResult(SummaryOutcome.DidNotAnswer, didNotAnswer.Said),
        SummaryProviderAnswer.NotAvailable notAvailable =>
            new SummaryResult(SummaryOutcome.NotSent, notAvailable.Said, JobFailure.NoSummariserOnThisMachine),
        SummaryProviderAnswer.MemoryInTheWay inTheWay =>
            new SummaryResult(SummaryOutcome.NotSent, inTheWay.Said, JobFailure.MemoryFileInTheWay),
        _ => throw new ArgumentOutOfRangeException(
            nameof(answer), answer, $"{answer.GetType()} is Extracted, and files rather than becoming a SummaryResult here."),
    };
}
