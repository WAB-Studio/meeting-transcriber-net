using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Processing.Jobs;

public sealed record RecoveryResult(IReadOnlyList<Guid> Stopped, IReadOnlyList<string> Left);

public static class RestartRecovery
{
    public static RecoveryResult Recover(RunnerLease lease, Guid? runningHere = null)
    {
        try
        {
            using var context = CorpusDatabase.Open(lease.Root);
            using var transaction = context.Database.BeginTransaction();

            var stopped = new List<Guid>();
            foreach (var job in context.ProcessingJobs.Where(job => job.State == JobState.Running))
            {
                if (job.Id != runningHere && job.RecoverAfterRestart())
                {
                    stopped.Add(job.Id);
                }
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
