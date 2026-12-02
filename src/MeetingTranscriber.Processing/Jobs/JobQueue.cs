using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Processing.Jobs;

internal readonly record struct StartedJob(Guid Id, Guid MeetingId, int Attempt);

internal static class JobQueue
{
    public static List<ProcessingJob> Due(CorpusDbContext context, JobKind kind, UtcTimestamp now) =>
        [.. context.ProcessingJobs
            .Where(job => job.Kind == kind
                && (job.State == JobState.Pending || job.State == JobState.FailedRetryable))
            .OrderBy(job => job.CreatedAt)
            .ToList()
            .Where(job => job.IsDue(now))];

    public static StartedJob? TryStart(DirectoryInfo root, Guid jobId, UtcTimestamp startedAt, JobKind kind)
    {
        using var context = CorpusDatabase.Open(root);
        using var transaction = context.Database.BeginTransaction();

        var job = context.ProcessingJobs.FirstOrDefault(row => row.Id == jobId);
        if (job is null || job.Kind != kind || !job.IsDue(startedAt))
        {
            return null;
        }

        job.Start(startedAt);
        context.SaveChanges();
        transaction.Commit();

        return new StartedJob(job.Id, job.MeetingId, job.Attempt);
    }

    public static ProcessingJob? FindStillRunning(CorpusDbContext context, StartedJob started)
    {
        var job = context.ProcessingJobs.FirstOrDefault(row => row.Id == started.Id);
        return job is { State: JobState.Running } && job.Attempt == started.Attempt ? job : null;
    }

    public static string Superseded(Guid id, string? said) =>
        $"{id}: the job was moved by something else while its call ran, so it was left as it stood: {said}";
}
