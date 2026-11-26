using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Summaries;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Jobs;

public sealed record JobsRun(IReadOnlyList<Guid> Ran, IReadOnlyList<string> Left);

public static class JobRunner
{
    public static readonly TimeSpan HowOftenTheQueueIsLookedAt = TimeSpan.FromSeconds(5);

    public const int TimesASummaryIsTried = 3;

    public static readonly TimeSpan HowOftenARunningSummaryIsWatched = TimeSpan.FromSeconds(1);

    public static Duration WaitBeforeTryingASummaryAgain(int attempt) => attempt switch
    {
        1 => Duration.FromTimeSpan(TimeSpan.FromMinutes(1)),
        2 => Duration.FromTimeSpan(TimeSpan.FromMinutes(5)),
        _ => throw new ArgumentOutOfRangeException(
            nameof(attempt), attempt, "A summary job only waits to be tried again after its first or second attempt."),
    };

    public static Task<JobsRun> RunWhatIsDueAsync(
        RunnerLease lease,
        TimeProvider clock,
        SendingToTheProvider send,
        CancellationToken stopping = default,
        ISummaryProvider? summarise = null)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(send);

        return RunAsync(lease, clock, send, stopping, summarise, transcriptions: true, inFlight: null);
    }

    private static async Task<JobsRun> RunAsync(
        RunnerLease lease,
        TimeProvider clock,
        SendingToTheProvider send,
        CancellationToken stopping,
        ISummaryProvider? summarise,
        bool transcriptions,
        SummaryInFlight? inFlight)
    {
        var root = lease.Root;
        var ran = new List<Guid>();
        var left = new List<string>();

        try
        {
            var now = UtcTimestamp.From(clock.GetUtcNow());

            List<ProcessingJob> due;
            using (var reading = CorpusDatabase.Open(root))
            {
                due = transcriptions ? DueOfKind(reading, JobKind.Transcribe, now) : [];

                if (summarise is not null)
                {
                    due.AddRange(DueOfKind(reading, JobKind.Extract, now));
                }
            }

            foreach (var candidate in due)
            {
                if (stopping.IsCancellationRequested)
                {
                    break;
                }

                var startedAt = UtcTimestamp.From(clock.GetUtcNow());

                if (candidate.Kind == JobKind.Extract)
                {
                    inFlight?.Name(candidate.Id);
                }

                TakenJob? taken;

                try
                {
                    taken = Take(root, candidate.Id, startedAt, candidate.Kind);
                }
                catch
                {
                    inFlight?.Name(null);
                    throw;
                }

                if (taken is not { } job)
                {
                    inFlight?.Name(null);
                    continue;
                }

                ran.Add(candidate.Id);

                if (candidate.Kind == JobKind.Transcribe)
                {
                    var ended = await Called(
                            () => TranscribingAMeeting.TranscribeAsync(root, candidate.Id, send, clock, stopping),
                            stopping)
                        .ConfigureAwait(false);

                    left.AddRange(Settle(
                        root, candidate.Id, job.MeetingId, job.Attempt, ended, UtcTimestamp.From(clock.GetUtcNow())));
                }
                else
                {
                    try
                    {
                        left.AddRange(await RunSummaryAsync(
                                root, candidate.Id, job.Attempt, summarise!, clock, stopping)
                            .ConfigureAwait(false));
                    }
                    finally
                    {
                        inFlight?.Name(null);
                    }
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

        return new JobsRun(ran, left);
    }

    public static async Task<JobsRun> SendAgainAsync(
        RunnerLease lease,
        Guid jobId,
        UtcTimestamp approvedAt,
        TimeProvider clock,
        SendingToTheProvider send,
        CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(send);

        var root = lease.Root;
        var startedAt = UtcTimestamp.From(clock.GetUtcNow());

        var taken = Take(root, jobId, startedAt, JobKind.Transcribe)
            ?? throw new InvalidOperationException(
                $"Job {jobId} is not a transcription waiting to be sent, so nothing is sent for it.");

        var ended = await Called(
                () => TranscribingAMeeting.TranscribeAgainAsync(root, jobId, approvedAt, send, clock, stopping),
                stopping)
            .ConfigureAwait(false);

        var left = Settle(
            root, jobId, taken.MeetingId, taken.Attempt, ended, UtcTimestamp.From(clock.GetUtcNow()));

        return new JobsRun([jobId], left);
    }

    private sealed class SummaryInFlight
    {
        private readonly Lock _gate = new();
        private Guid? _job;

        public Guid? Job
        {
            get
            {
                lock (_gate)
                {
                    return _job;
                }
            }
        }

        public void Name(Guid? job)
        {
            lock (_gate)
            {
                _job = job;
            }
        }
    }

    private readonly record struct TakenJob(Guid MeetingId, int Attempt);

    private static List<ProcessingJob> DueOfKind(CorpusDbContext reading, JobKind kind, UtcTimestamp now) =>
        [.. reading.ProcessingJobs
            .Where(job => job.Kind == kind
                && (job.State == JobState.Pending || job.State == JobState.FailedRetryable))
            .OrderBy(job => job.CreatedAt)
            .ToList()
            .Where(job => job.IsDue(now))];

    private static TakenJob? Take(DirectoryInfo root, Guid jobId, UtcTimestamp startedAt, JobKind kind)
    {
        using var taking = CorpusDatabase.Open(root);
        using var transaction = taking.Database.BeginTransaction();

        var job = taking.ProcessingJobs.FirstOrDefault(row => row.Id == jobId);
        if (job is null || job.Kind != kind || !job.IsDue(startedAt))
        {
            return null;
        }

        job.Start(startedAt);
        taking.SaveChanges();
        transaction.Commit();

        return new TakenJob(job.MeetingId, job.Attempt);
    }

    private static async Task<TranscriptionEnded> Called(
        Func<Task<TranscriptionEnded>> attempt, CancellationToken stopping)
    {
        try
        {
            return await attempt().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            return new TranscriptionEnded(
                TranscriptionOutcome.MayHaveBeenCharged,
                "The transcription stopped in a way this runner did not expect: "
                + $"{thrown.Message} Whether the provider charged for it is not something "
                + "this end can tell, so nothing is sent again on its own.");
        }
    }

    private static IReadOnlyList<string> Settle(
        DirectoryInfo root, Guid jobId, Guid meetingId, int attempt, TranscriptionEnded ended, UtcTimestamp now)
    {
        using var writing = CorpusDatabase.Open(root);
        var fresh = writing.ProcessingJobs.FirstOrDefault(row => row.Id == jobId);

        if (fresh is null || fresh.State != JobState.Running || fresh.Attempt != attempt)
        {
            return
            [
                $"{meetingId}: the job was {fresh?.State} at attempt {fresh?.Attempt} by the time "
                + $"its call ended, so it was left as it stood: {ended.Said}",
            ];
        }

        Apply(fresh, ended, now);
        var left = new List<string>();
        var moved = false;

        try
        {
            writing.SaveChanges();
            moved = true;
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            left.Add($"{meetingId}: the job's own move could not be written: {refused.Message}");
        }

        if (moved && ended.Outcome == TranscriptionOutcome.Filed)
        {
            try
            {
                if (new CorpusSettings(writing).WhenARecordingEnds() == PostRecordingAction.TranscribeAndSummarise)
                {
                    _ = new MeetingJobs(writing, now).TakeIfOffered(meetingId, JobKind.Extract);
                }
            }
            catch (Exception refused) when (refused is not OutOfMemoryException)
            {
                left.Add($"{meetingId}: the summary could not be queued: {refused.Message}");
            }
        }

        if (ended.Said is not null)
        {
            left.Add($"{meetingId}: {ended.Said}");
        }

        return left;
    }

    private static async Task<IReadOnlyList<string>> RunSummaryAsync(
        DirectoryInfo root,
        Guid jobId,
        int attempt,
        ISummaryProvider summarise,
        TimeProvider clock,
        CancellationToken stopping)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var watcher = WatchTheRunningSummary(root, jobId, attempt, clock, linked);

        try
        {
            SummaryEnded ended;

            try
            {
                ended = await SummarisingAMeeting.SummariseAsync(root, jobId, summarise, clock, linked.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                return [];
            }

            return SettleSummary(root, jobId, attempt, ended, clock);
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
            await watcher.ConfigureAwait(false);
        }
    }

    private static async Task WatchTheRunningSummary(
        DirectoryInfo root,
        Guid jobId,
        int attempt,
        TimeProvider clock,
        CancellationTokenSource linked)
    {
        try
        {
            while (true)
            {
                await Task.Delay(HowOftenARunningSummaryIsWatched, clock, linked.Token).ConfigureAwait(false);

                using var reading = CorpusDatabase.Open(root);
                var job = reading.ProcessingJobs.AsNoTracking().FirstOrDefault(row => row.Id == jobId);

                if (job is null || job.State != JobState.Running || job.Attempt != attempt)
                {
                    await linked.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            _ = thrown;
        }
    }

    private static IReadOnlyList<string> SettleSummary(
        DirectoryInfo root, Guid jobId, int attempt, SummaryEnded ended, TimeProvider clock)
    {
        if (ended.Outcome == SummaryOutcome.Filed)
        {
            return NameTheMeeting(root, jobId, clock);
        }

        var now = UtcTimestamp.From(clock.GetUtcNow());

        using var writing = CorpusDatabase.Open(root);
        var fresh = writing.ProcessingJobs.FirstOrDefault(row => row.Id == jobId);

        if (fresh is null || fresh.State != JobState.Running || fresh.Attempt != attempt)
        {
            return
            [
                $"{jobId}: the job was {fresh?.State} at attempt {fresh?.Attempt} by the time its "
                + $"call ended, so it was left as it stood: {ended.Said}",
            ];
        }

        ApplySummary(fresh, ended, attempt, now);
        var left = new List<string>();

        try
        {
            writing.SaveChanges();
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            left.Add($"{jobId}: the job's own move could not be written: {refused.Message}");
        }

        if (ended.Said is not null)
        {
            left.Add($"{jobId}: {ended.Said}");
        }

        return left;
    }

    private static IReadOnlyList<string> NameTheMeeting(DirectoryInfo root, Guid jobId, TimeProvider clock)
    {
        try
        {
            using var context = CorpusDatabase.Open(root);

            var accepted = context.ExtractionRuns
                .AsNoTracking()
                .Where(run => run.JobId == jobId && run.AcceptedAt != null && run.OutputArtifactId != null)
                .Select(run => new { run.MeetingId, run.OutputArtifactId })
                .FirstOrDefault();

            if (accepted is null)
            {
                return [];
            }

            var kept = context.Artifacts
                .AsNoTracking()
                .Where(artifact => artifact.Id == accepted.OutputArtifactId)
                .Select(artifact => artifact.RelativePath)
                .First();

            var title = ExtractionReader.Read(File.ReadAllBytes(CorpusFiles.Locate(root, kept).FullName))
                .Document?.Title;

            if (title is not null)
            {
                _ = new MeetingRepository(context, clock).NameIfUntitled(accepted.MeetingId, title);
            }

            return [];
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            return [$"{jobId}: the meeting could not be named from its summary: {refused.Message}"];
        }
    }

    private static void ApplySummary(ProcessingJob job, SummaryEnded ended, int attempt, UtcTimestamp now)
    {
        switch (ended.Outcome)
        {
            case SummaryOutcome.DidNotAnswer when attempt < TimesASummaryIsTried:
                job.FailRetryable(
                    ended.Said ?? "The summariser did not answer.",
                    now + WaitBeforeTryingASummaryAgain(attempt));
                break;

            case SummaryOutcome.DidNotAnswer:
                job.FailPermanently(
                    JobFailure.SummariserFailed,
                    ended.Said ?? "The summariser did not answer, even after being tried again.",
                    now);
                break;

            case SummaryOutcome.NotSent:
                job.FailPermanently(ended.Failure!.Value, ended.Said!, now);
                break;

            default:
                throw new InvalidOperationException($"Unknown summary outcome '{ended.Outcome}'.");
        }
    }

    public static async Task PumpAsync(
        DirectoryInfo root,
        TimeProvider clock,
        SendingToTheProvider send,
        TimeSpan howOften,
        CancellationToken stopping,
        ISummaryProvider? summarise = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(send);

        RunnerLease? lease = null;
        var inFlight = new SummaryInFlight();
        Task? lane = null;

        try
        {
            while (true)
            {
                try
                {
                    if (CorpusDatabase.HoldsACorpus(root))
                    {
                        lease ??= RunnerLease.TryTake(root);

                        if (lease is not null && JobsARestartFound.Holding(lease, () => inFlight.Job).Left.Count == 0)
                        {
                            _ = await RunAsync(lease, clock, send, stopping, null, transcriptions: true, inFlight: null)
                                .ConfigureAwait(false);

                            if (summarise is not null && lane is not { IsCompleted: false })
                            {
                                var held = lease;
                                lane = Task.Run(
                                    () => RunAsync(held, clock, send, stopping, summarise, transcriptions: false, inFlight),
                                    CancellationToken.None);
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception thrown) when (thrown is not OutOfMemoryException)
                {
                    _ = thrown;
                }

                await Task.Delay(howOften, clock, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        finally
        {
            if (lane is not null)
            {
                try
                {
                    await lane.ConfigureAwait(false);
                }
                catch (Exception thrown) when (thrown is not OutOfMemoryException)
                {
                    _ = thrown;
                }
            }

            lease?.Dispose();
        }
    }

    private static void Apply(ProcessingJob job, TranscriptionEnded ended, UtcTimestamp now)
    {
        switch (ended.Outcome)
        {
            case TranscriptionOutcome.Filed:
            case TranscriptionOutcome.AlreadyTranscribed:
                job.Succeed(now);
                break;

            case TranscriptionOutcome.NothingWasCharged:
                job.FailPermanently(ended.Failure!.Value, ended.Said!, now);
                break;

            case TranscriptionOutcome.MayHaveBeenCharged:
                job.AwaitUser(ended.Said!);
                break;

            default:
                throw new InvalidOperationException($"Unknown transcription outcome '{ended.Outcome}'.");
        }
    }
}
