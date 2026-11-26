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

    public static async Task RunAsync(
        DirectoryInfo root,
        TimeProvider clock,
        SendingToTheProvider send,
        TimeSpan pollInterval,
        CancellationToken stopping,
        ISummaryProvider? summarise = null)
    {
        RunnerLease? lease = null;
        var inFlight = new InFlightJob();
        Task? summaries = null;

        try
        {
            while (true)
            {
                try
                {
                    if (CorpusDatabase.HoldsACorpus(root)
                        && (lease ??= RunnerLease.TryTake(root)) is { } held
                        && RestartRecovery.Recover(held, inFlight.Id).Left.Count == 0)
                    {
                        _ = await RunDueAsync(held, clock, send, stopping).ConfigureAwait(false);

                        if (summarise is not null && summaries is not { IsCompleted: false })
                        {
                            summaries = Task.Run(
                                () => RunPassAsync(held, clock, send, stopping, summarise, transcriptions: false, inFlight),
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
                }

                await Task.Delay(pollInterval, clock, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        finally
        {
            if (summaries is not null)
            {
                try
                {
                    await summaries.ConfigureAwait(false);
                }
                catch (Exception thrown) when (thrown is not OutOfMemoryException)
                {
                }
            }

            lease?.Dispose();
        }
    }

    public static Task<JobRunResult> RunDueAsync(
        RunnerLease lease,
        TimeProvider clock,
        SendingToTheProvider send,
        CancellationToken stopping = default,
        ISummaryProvider? summarise = null) =>
        RunPassAsync(lease, clock, send, stopping, summarise, transcriptions: true, inFlight: null);

    public static async Task<JobRunResult> SendAgainAsync(
        RunnerLease lease,
        Guid jobId,
        UtcTimestamp approvedAt,
        TimeProvider clock,
        SendingToTheProvider send,
        CancellationToken stopping = default)
    {
        var root = lease.Root;
        var started = JobQueue.TryStart(root, jobId, UtcTimestamp.From(clock.GetUtcNow()), JobKind.Transcribe)
            ?? throw new InvalidOperationException(
                $"Job {jobId} is not a transcription waiting to be sent, so nothing is sent for it.");

        var left = await TranscriptionJobHandler.RunAsync(
                root,
                started,
                () => TranscribingAMeeting.TranscribeAgainAsync(root, jobId, approvedAt, send, clock, stopping),
                clock,
                stopping)
            .ConfigureAwait(false);

        return new JobRunResult([jobId], left);
    }

    private static async Task<JobRunResult> RunPassAsync(
        RunnerLease lease,
        TimeProvider clock,
        SendingToTheProvider send,
        CancellationToken stopping,
        ISummaryProvider? summarise,
        bool transcriptions,
        InFlightJob? inFlight)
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
                due = transcriptions ? JobQueue.Due(context, JobKind.Transcribe, now) : [];
                if (summarise is not null)
                {
                    due.AddRange(JobQueue.Due(context, JobKind.Extract, now));
                }
            }

            foreach (var candidate in due)
            {
                if (stopping.IsCancellationRequested)
                {
                    break;
                }

                var isSummary = candidate.Kind == JobKind.Extract;
                if (isSummary && inFlight is not null)
                {
                    inFlight.Id = candidate.Id;
                }

                try
                {
                    if (JobQueue.TryStart(root, candidate.Id, UtcTimestamp.From(clock.GetUtcNow()), candidate.Kind)
                        is not { } started)
                    {
                        continue;
                    }

                    ran.Add(candidate.Id);
                    left.AddRange(isSummary
                        ? await SummaryJobHandler.RunAsync(root, started, summarise!, clock, stopping).ConfigureAwait(false)
                        : await TranscriptionJobHandler.RunAsync(
                                root,
                                started,
                                () => TranscribingAMeeting.TranscribeAsync(root, candidate.Id, send, clock, stopping),
                                clock,
                                stopping)
                            .ConfigureAwait(false));
                }
                finally
                {
                    inFlight?.Id = null;
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            left.Add(thrown.Message);
        }

        return new JobRunResult(ran, left);
    }

    private sealed class InFlightJob
    {
        private readonly Lock _gate = new();
        private Guid? _id;

        public Guid? Id
        {
            get { lock (_gate) { return _id; } }
            set { lock (_gate) { _id = value; } }
        }
    }
}
