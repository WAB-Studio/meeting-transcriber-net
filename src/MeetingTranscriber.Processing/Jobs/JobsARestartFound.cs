using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Jobs;

public sealed record RestartSettled(IReadOnlyList<Guid> Stopped, IReadOnlyList<string> Left);

public static class JobsARestartFound
{
    public static RestartSettled Holding(RunnerLease lease) => Holding(lease, static () => null);

    internal static RestartSettled Holding(RunnerLease lease, Func<Guid?> runningHere)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(runningHere);

        try
        {
            using var context = CorpusDatabase.Open(lease.Root);
            using var recovering = context.Database.BeginTransaction();

            var stopped = new List<Guid>();
            var ours = runningHere();

            foreach (var job in context.ProcessingJobs.Where(job => job.State == JobState.Running))
            {
                if (job.Id != ours && job.RecoverAfterRestart())
                {
                    stopped.Add(job.Id);
                }
            }

            context.SaveChanges();
            recovering.Commit();

            return new RestartSettled(stopped, []);
        }
        catch (Exception thrown) when (Absorbable(thrown))
        {
            return new RestartSettled([], [thrown.Message]);
        }
    }

    public static RestartSettled In(DirectoryInfo root)
    {
        ArgumentNullException.ThrowIfNull(root);

        try
        {
            if (!CorpusDatabase.HoldsACorpus(root))
            {
                return new RestartSettled([], []);
            }

            using var lease = RunnerLease.TryTake(root);

            if (lease is null)
            {
                return new RestartSettled(
                    [],
                    [
                        "the corpus's runner lease is held by another process — another instance "
                        + "of this application, or something reading the folder — so nothing was "
                        + "stopped",
                    ]);
            }

            return Holding(lease);
        }
        catch (Exception thrown) when (Absorbable(thrown))
        {
            return new RestartSettled([], [thrown.Message]);
        }
    }

    private static bool Absorbable(Exception thrown) => thrown is not OutOfMemoryException;
}
