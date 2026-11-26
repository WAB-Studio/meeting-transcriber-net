namespace MeetingTranscriber.Audio.Spool;

// A mark is a file whose meaning is that a process holds it open, never that it exists: Windows
// closes a dead process's handles, so a crash lifts every mark it held and no folder is stranded.
// This rests on a file system that enforces share modes, which the corpus's local volume does.
internal static class HeldMark
{
    // Waits out a reader holding the mark for one open (a listing asks once per folder), and is far
    // shorter than what a real holder holds it for: a save or a meeting.
    private static readonly TimeSpan WaitsOutAQuestion = TimeSpan.FromSeconds(2);

    internal static FileInfo In(DirectoryInfo folder, string name) => new(Path.Combine(folder.FullName, name));

    internal static bool IsHeldIn(FileInfo mark)
    {
        try
        {
            using var reading = new FileStream(
                mark.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (Exception unheld) when (unheld is FileNotFoundException or DirectoryNotFoundException
            or UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    // Take refuses a second holder; Join lets any number share the mark.
    internal static FileStream Take(FileInfo mark) => Claim(mark, FileShare.Read);

    internal static FileStream Join(FileInfo mark) => Claim(mark, FileShare.ReadWrite);

    private static FileStream Claim(FileInfo mark, FileShare besideIt)
    {
        var waitingSince = Environment.TickCount64;

        while (true)
        {
            try
            {
                return new FileStream(
                    mark.FullName, FileMode.Create, FileAccess.Write, besideIt, bufferSize: 1);
            }
            catch (IOException held) when (held is not DirectoryNotFoundException
                && Environment.TickCount64 - waitingSince < WaitsOutAQuestion.TotalMilliseconds)
            {
                Thread.Sleep(25);
            }
        }
    }
}
