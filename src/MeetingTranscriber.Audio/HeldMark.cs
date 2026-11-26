namespace MeetingTranscriber.Audio;

internal static class HeldMark
{
    private static readonly TimeSpan WaitsOutAQuestion = TimeSpan.FromSeconds(2);

    internal static bool IsHeldIn(FileInfo mark)
    {
        try
        {
            using var reading = new FileStream(
                mark.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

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

            catch (DirectoryNotFoundException)
            {
                throw;
            }
            catch (IOException) when (
                Environment.TickCount64 - waitingSince < WaitsOutAQuestion.TotalMilliseconds)
            {
                Thread.Sleep(25);
            }
        }
    }
}
