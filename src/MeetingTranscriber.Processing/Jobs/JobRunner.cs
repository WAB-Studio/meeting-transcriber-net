using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Summaries;

namespace MeetingTranscriber.Processing.Jobs;

public sealed record JobRunResult(IReadOnlyList<Guid> Ran, IReadOnlyList<string> Left);

public static class JobRunner
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    // Transcriptions run inline on the poll; summaries, which can take minutes, run beside it.
    public static async Task RunAsync(
        DirectoryInfo root,
        TimeProvider clock,
        TranscriptionSender send,
        TimeSpan pollInterval,
        CancellationToken stopping,
        ISummaryProvider? summarise = null)
    {
        RunnerLease? lease = null;
        var recovered = false;
        var summaries = Task.CompletedTask;

        try
        {
            while (true)
            {
                try
                {
                    // Recovery runs once per lease: while this process holds it every Running job is
                    // its own, and any other was cut off by whoever held the lease before.
                    if (CorpusDatabase.HoldsACorpus(root)
                        && (lease ??= RunnerLease.TryTake(root)) is { } held
                        && (recovered || (recovered = RestartRecovery.Recover(held).Left.Count == 0)))
                    {
                        _ = await RunDueAsync(held, clock, send, stopping).ConfigureAwait(false);

                        if (summarise is not null && summaries.IsCompleted)
                        {
                            summaries = Task.Run(
                                () => RunPassAsync(held, clock, send, summarise, [JobKind.Extract], stopping),
                                CancellationToken.None);
                        }
                    }
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception thrown) when (thrown is not OutOfMemoryException)
                {
                    // Tried again at the next poll; nothing but a stop ends the pump.
                }

                await Task.Delay(pollInterval, clock, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        finally
        {
            try
            {
                await summaries.ConfigureAwait(false);
            }
            catch (Exception thrown) when (thrown is not OutOfMemoryException)
            {
            }

            lease?.Dispose();
        }
    }

    public static Task<JobRunResult> RunDueAsync(
        RunnerLease lease,
        TimeProvider clock,
        TranscriptionSender send,
        CancellationToken stopping = default,
        ISummaryProvider? summarise = null) =>
        RunPassAsync(
            lease,
            clock,
            send,
            summarise,
            summarise is null ? [JobKind.Transcribe] : [JobKind.Transcribe, JobKind.Extract],
            stopping);

    // Re-transcribing spends Deepgram credits again: only called once a person approved the cost.
    public static async Task<JobRunResult> SendAgainAsync(
        RunnerLease lease,
        Guid jobId,
        UtcTimestamp approvedAt,
        TimeProvider clock,
        TranscriptionSender send,
        CancellationToken stopping = default)
    {
        var root = lease.Root;
        var started = JobQueue.TryStart(root, jobId, UtcTimestamp.From(clock.GetUtcNow()), JobKind.Transcribe)
            ?? throw new InvalidOperationException(
                $"Job {jobId} is not a transcription waiting to be sent, so nothing is sent for it.");

        var left = await TranscriptionJobHandler.RunAsync(
                root,
                started,
                () => TranscriptionService.TranscribeAgainAsync(root, jobId, approvedAt, send, clock, stopping),
                clock,
                stopping)
            .ConfigureAwait(false);

        return new JobRunResult([jobId], left);
    }

    private static async Task<JobRunResult> RunPassAsync(
        RunnerLease lease,
        TimeProvider clock,
        TranscriptionSender send,
        ISummaryProvider? summarise,
        JobKind[] kinds,
        CancellationToken stopping)
    {
        var root = lease.Root;
        var ran = new List<Guid>();
        var left = new List<string>();

        try
        {
            var now = UtcTimestamp.From(clock.GetUtcNow());
            List<ProcessingJob> due;
            using (var context = CorpusDatabase.Open(root))
            {
                due = [.. kinds.SelectMany(kind => JobQueue.Due(context, kind, now))];
            }

            foreach (var candidate in due)
            {
                if (stopping.IsCancellationRequested)
                {
                    break;
                }

                // A person may have moved it since the read above.
                if (JobQueue.TryStart(root, candidate.Id, UtcTimestamp.From(clock.GetUtcNow()), candidate.Kind)
                    is not { } started)
                {
                    continue;
                }

                ran.Add(candidate.Id);
                left.AddRange(candidate.Kind == JobKind.Extract
                    ? await SummaryJobHandler.RunAsync(root, started, summarise!, clock, stopping).ConfigureAwait(false)
                    : await TranscriptionJobHandler.RunAsync(
                            root,
                            started,
                            () => TranscriptionService.TranscribeAsync(root, candidate.Id, send, clock, stopping),
                            clock,
                            stopping)
                        .ConfigureAwait(false));
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // A call cut off here stays Running; the next lease holder's recovery settles it.
            throw;
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            left.Add(thrown.Message);
        }

        return new JobRunResult(ran, left);
    }
}
