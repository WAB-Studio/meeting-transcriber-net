namespace MeetingTranscriber.Processing.Jobs;

// Whoever holds this is the only process that may start a job in the corpus or settle one a
// restart found running. Held-ness is what counts: a process that dies lets it go with its handle.
public sealed class RunnerLease : IDisposable
{
    public const string FileName = "runner.mark";

    private static readonly TimeSpan WaitsOutAQuestion = TimeSpan.FromSeconds(2);

    private readonly FileStream handle;

    private RunnerLease(DirectoryInfo root, FileStream handle)
    {
        Root = root;
        this.handle = handle;
    }

    public DirectoryInfo Root { get; }

    public static RunnerLease? TryTake(DirectoryInfo root)
    {
        var mark = Path.Combine(root.FullName, FileName);
        var waitingSince = Environment.TickCount64;

        while (true)
        {
            try
            {
                return new RunnerLease(
                    root, new FileStream(mark, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 1));
            }
            catch (IOException held) when (held is not DirectoryNotFoundException)
            {
                // Waited out briefly, so something reading the mark in passing is not taken for a holder.
                if (Environment.TickCount64 - waitingSince >= WaitsOutAQuestion.TotalMilliseconds)
                {
                    return null;
                }

                Thread.Sleep(25);
            }
        }
    }

    public void Dispose() => handle.Dispose();
}
