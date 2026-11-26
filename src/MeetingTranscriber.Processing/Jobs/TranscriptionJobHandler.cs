using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings.Settings;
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
            // The audio may already have reached Deepgram: never re-sent on its own.
            ended = new TranscriptionResult(
                TranscriptionOutcome.MayHaveBeenCharged,
                $"The transcription stopped unexpectedly: {thrown.Message} Whether the provider charged "
                + "for it cannot be told, so nothing is sent again on its own.");
        }

        var now = UtcTimestamp.From(clock.GetUtcNow());
        using var context = CorpusDatabase.Open(root);
        if (JobQueue.FindStillRunning(context, started) is not { } job)
        {
            return [JobQueue.Superseded(started.MeetingId, ended.Said)];
        }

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

        var left = new List<string>();
        try
        {
            context.SaveChanges();
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            return [$"{started.MeetingId}: the job's own move could not be written: {refused.Message}", .. Said(started, ended)];
        }

        try
        {
            if (ended.Outcome == TranscriptionOutcome.Filed
                && new CorpusSettings(context).WhenARecordingEnds() == PostRecordingAction.TranscribeAndSummarise)
            {
                _ = new MeetingJobs(context, now).TakeIfOffered(started.MeetingId, JobKind.Extract);
            }
        }
        catch (Exception refused) when (refused is not OutOfMemoryException)
        {
            left.Add($"{started.MeetingId}: the summary could not be queued: {refused.Message}");
        }

        return [.. left, .. Said(started, ended)];
    }

    private static IEnumerable<string> Said(StartedJob started, TranscriptionResult ended) =>
        ended.Said is null ? [] : [$"{started.MeetingId}: {ended.Said}"];
}
