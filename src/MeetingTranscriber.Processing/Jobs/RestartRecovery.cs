using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Processing.Jobs;

public sealed record RecoveryResult(IReadOnlyList<Guid> Stopped, IReadOnlyList<string> Left);

// A job found Running by whoever takes the lease was cut off mid-call. Whether Deepgram or
// Claude Code already charged for it cannot be known, so it waits on a person (awaiting_user).
public static class RestartRecovery
{
    public static RecoveryResult Recover(RunnerLease lease)
    {
        try
        {
            using var context = CorpusDatabase.Open(lease.Root);
            using var transaction = context.Database.BeginTransaction();

            var stopped = new List<Guid>();
            foreach (var job in context.ProcessingJobs.Where(job => job.State == JobState.Running))
            {
                job.RecoverAfterRestart();
                stopped.Add(job.Id);
            }

            context.SaveChanges();
            transaction.Commit();
            return new RecoveryResult(stopped, []);
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            return new RecoveryResult([], [thrown.Message]);
        }
    }

    public static RecoveryResult RecoverIn(DirectoryInfo root)
    {
        try
        {
            if (!CorpusDatabase.HoldsACorpus(root))
            {
                return new RecoveryResult([], []);
            }

            using var lease = RunnerLease.TryTake(root);
            return lease is null
                ? new RecoveryResult([], ["the corpus's runner lease is held by another process, so nothing was stopped"])
                : Recover(lease);
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            return new RecoveryResult([], [thrown.Message]);
        }
    }
}
