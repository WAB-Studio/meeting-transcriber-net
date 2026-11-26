namespace MeetingTranscriber.Processing.Jobs;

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
        ArgumentNullException.ThrowIfNull(root);

        var mark = new FileInfo(Path.Combine(root.FullName, FileName));
        var waitingSince = Environment.TickCount64;

        while (true)
        {
            try
            {
                var handle = new FileStream(
                    mark.FullName, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 1);
                return new RunnerLease(root, handle);
            }

            catch (DirectoryNotFoundException)
            {
                throw;
            }
            catch (IOException) when (
                Environment.TickCount64 - waitingSince < WaitsOutAQuestion.TotalMilliseconds)
            {
                Thread.Sleep(25);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    public void Dispose() => handle.Dispose();
}
