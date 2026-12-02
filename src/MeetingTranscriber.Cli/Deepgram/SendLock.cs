namespace MeetingTranscriber.Cli.Deepgram;

// Held for a whole live run over the folder its responses land in. Each run reads that folder to
// decide what is already paid for, so two runs at once would both buy every file. What counts is
// the handle being held, not the file existing, so a mark left by a dead run is simply rewritten.
// Only as good as the volume's share-mode enforcement: a network share may not honour it.
public sealed class SendLock : IDisposable
{
    // Not .json: LiveRun.Of lists *.json as the responses already bought.
    public const string FileName = "sending.mark";

    // Waits out a scanner or sync client briefly opening the file; a real holder holds it minutes.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private readonly FileStream held;

    private SendLock(FileStream held) => this.held = held;

    public static SendLock Take(DirectoryInfo folder)
    {
        var mark = Path.Combine(folder.FullName, FileName);
        var waitingSince = Environment.TickCount64;

        while (true)
        {
            try
            {
                // FileShare.Read admits no second writer, which is what excludes a second run.
                return new SendLock(new FileStream(mark, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 1));
            }
            // The folder is gone: neither waited out nor reported as another run.
            catch (DirectoryNotFoundException)
            {
                throw;
            }
            catch (IOException) when (Environment.TickCount64 - waitingSince < Patience.TotalMilliseconds)
            {
                Thread.Sleep(25);
            }
            catch (Exception wouldNotTakeIt) when (wouldNotTakeIt is IOException or UnauthorizedAccessException)
            {
                throw new CommandException(
                    $"'{folder.FullName}' could not be claimed for this run, so nothing was sent: "
                    + $"{wouldNotTakeIt.Message} A live run holds a '{FileName}' in the folder its "
                    + "responses land in for as long as it lasts, because what is in that folder is "
                    + "what decides which files need not be bought — two runs over one folder would "
                    + "both read it as unanswered and both pay for the same audio. If another run "
                    + "is under way, let it finish or point this one at a folder of its own.");
            }
        }
    }

    public void Dispose() => held.Dispose();
}
