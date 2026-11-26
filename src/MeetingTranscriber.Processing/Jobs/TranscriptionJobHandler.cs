using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Intake;

namespace MeetingTranscriber.Processing.Jobs;

internal static class TranscriptionJobHandler
{
    public static async Task<IReadOnlyList<string>> RunAsync(
        DirectoryInfo root,
        StartedJob started,
        Func<Task<TranscriptionResult>> transcribe,
        TimeProvider clock,
        CancellationToken stopping)
    {
        TranscriptionResult ended;
        try
        {
            ended = await transcribe().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            ended = new TranscriptionResult(
                TranscriptionOutcome.MayHaveBeenCharged,
                $"The transcription stopped unexpectedly: {thrown.Message} Whether the provider charged "
                + "for it cannot be told, so nothing is sent again on its own.");
        }

        return Complete(root, started, ended, UtcTimestamp.From(clock.GetUtcNow()));
    }

    private static List<string> Complete(DirectoryInfo root, StartedJob started, TranscriptionResult ended, UtcTimestamp now)
    {
        using var context = CorpusDatabase.Open(root);
        if (JobQueue.FindStillRunning(context, started) is not { } job)
        {
            return [JobQueue.Superseded(started.MeetingId, ended.Said)];
        }

        Apply(job, ended, now);
        var left = new List<string>();

        try
        {
            context.SaveChanges();

            if (ended.Outcome == TranscriptionOutcome.Filed)
            {
                QueueSummary(context, started.MeetingId, now, left);
            }
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            left.Add($"{started.MeetingId}: the job's own move could not be written: {refused.Message}");
        }

        if (ended.Said is not null)
        {
            left.Add($"{started.MeetingId}: {ended.Said}");
        }

        return left;
    }

    private static void QueueSummary(CorpusDbContext context, Guid meetingId, UtcTimestamp now, List<string> left)
    {
        try
        {
            if (new CorpusSettings(context).WhenARecordingEnds() == PostRecordingAction.TranscribeAndSummarise)
            {
                _ = new MeetingJobs(context, now).TakeIfOffered(meetingId, JobKind.Extract);
            }
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            left.Add($"{meetingId}: the summary could not be queued: {refused.Message}");
        }
    }

    private static void Apply(ProcessingJob job, TranscriptionResult ended, UtcTimestamp now)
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
        }
    }
}
