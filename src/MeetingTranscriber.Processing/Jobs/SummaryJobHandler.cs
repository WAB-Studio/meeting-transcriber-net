using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Summaries;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Jobs;

public static class SummaryJobHandler
{
    private const int MaxAttempts = 3;

    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(1);

    public static Duration RetryDelay(int attempt) =>
        Duration.FromTimeSpan(TimeSpan.FromMinutes(attempt == 1 ? 1 : 5));

    // Spends Claude Code quota. A person stopping the job moves it out of Running; the watcher
    // sees that within a second and cancels the call.
    internal static async Task<IReadOnlyList<string>> RunAsync(
        DirectoryInfo root, StartedJob started, ISummaryProvider provider, TimeProvider clock, CancellationToken stopping)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var watcher = CancelWhenMovedAsync(root, started, clock, linked);

        try
        {
            SummaryResult ended;
            try
            {
                ended = await SummaryService.SummariseAsync(root, started.Id, provider, clock, linked.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stopping.IsCancellationRequested && linked.IsCancellationRequested)
            {
                return [];
            }

            return ended.Outcome == SummaryOutcome.Filed
                ? await FollowUpAsync(root, started.Id, provider, clock, stopping).ConfigureAwait(false)
                : Complete(root, started, ended, UtcTimestamp.From(clock.GetUtcNow()));
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
            await watcher.ConfigureAwait(false);
        }
    }

    private static async Task CancelWhenMovedAsync(
        DirectoryInfo root, StartedJob started, TimeProvider clock, CancellationTokenSource linked)
    {
        try
        {
            while (true)
            {
                await Task.Delay(WatchInterval, clock, linked.Token).ConfigureAwait(false);

                using var context = CorpusDatabase.Open(root);
                if (JobQueue.FindStillRunning(context, started) is null)
                {
                    await linked.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
        }
    }

    private static List<string> Complete(DirectoryInfo root, StartedJob started, SummaryResult ended, UtcTimestamp now)
    {
        using var context = CorpusDatabase.Open(root);
        if (JobQueue.FindStillRunning(context, started) is not { } job)
        {
            return [JobQueue.Superseded(started.Id, ended.Said)];
        }

        if (ended.Outcome == SummaryOutcome.NotSent)
        {
            job.FailPermanently(ended.Failure!.Value, ended.Said!, now);
        }
        else if (started.Attempt < MaxAttempts)
        {
            job.FailRetryable(ended.Said ?? "The summariser did not answer.", now + RetryDelay(started.Attempt));
        }
        else
        {
            job.FailPermanently(
                JobFailure.SummariserFailed, ended.Said ?? "The summariser did not answer, even after being tried again.", now);
        }

        var left = new List<string>();
        try
        {
            context.SaveChanges();
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            left.Add($"{started.Id}: the job's own move could not be written: {refused.Message}");
        }

        if (ended.Said is not null)
        {
            left.Add($"{started.Id}: {ended.Said}");
        }

        return left;
    }

    // The summary is filed and its job Succeeded before this runs, so nothing here can fail it, and a
    // restart in the middle finds no job Running: the label suggestion it cut off is not made again.
    private static async Task<IReadOnlyList<string>> FollowUpAsync(
        DirectoryInfo root, Guid jobId, ISummaryProvider provider, TimeProvider clock, CancellationToken stopping)
    {
        Guid meetingId;
        ExtractionDocument summary;

        try
        {
            using var context = CorpusDatabase.Open(root);

            var accepted = context.ExtractionRuns
                .AsNoTracking()
                .Where(run => run.JobId == jobId && run.AcceptedAt != null && run.OutputArtifactId != null)
                .Select(run => new { run.MeetingId, run.OutputArtifactId })
                .First();

            var kept = context.Artifacts
                .AsNoTracking()
                .Where(artifact => artifact.Id == accepted.OutputArtifactId)
                .Select(artifact => artifact.RelativePath)
                .First();

            meetingId = accepted.MeetingId;
            summary = ExtractionReader.Read(File.ReadAllBytes(CorpusFiles.Locate(root, kept).FullName)).Document!;
            if (summary.Title is { } title)
            {
                _ = new MeetingRepository(context, clock).NameIfUntitled(meetingId, title);
            }
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            return [$"{jobId}: the meeting could not be named from its summary: {refused.Message}"];
        }

        try
        {
            await LabelSuggestion.SuggestAsync(root, meetingId, summary, provider, clock, stopping).ConfigureAwait(false);
            return [];
        }
        catch (Exception refused) when (refused is not OutOfMemoryException && !stopping.IsCancellationRequested)
        {
            return [$"{jobId}: no labels were suggested: {refused.Message}"];
        }
    }
}
