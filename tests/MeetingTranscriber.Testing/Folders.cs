using System.Diagnostics;

namespace MeetingTranscriber.Testing;

public static class Folders
{
    private const int DefaultPatienceMilliseconds = 250;

    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);

    public static int MoveWaitingOutWhoeverHasIt(
        DirectoryInfo from,
        DirectoryInfo to,
        int patienceMilliseconds = DefaultPatienceMilliseconds)
    {
        var clock = Stopwatch.StartNew();
        var refusals = 0;

        while (true)
        {
            try
            {
                Directory.Move(from.FullName, to.FullName);
                return refusals;
            }
            catch (IOException refused) when (SomebodyIsStillReading(refused))
            {
                refusals++;

                if (clock.ElapsedMilliseconds >= patienceMilliseconds)
                {
                    throw new IOException(
                        $"'{from.FullName}' was still refused {refusals} times over "
                        + $"{clock.ElapsedMilliseconds} ms. Whatever reads a file the moment it is "
                        + "written has let go long before that, so look past it. Either a handle "
                        + "this suite still holds — a stream or a context never disposed, or a "
                        + "connection pool never emptied for this folder — or a refusal that is "
                        + "nobody's handle at all, which is what 0x80070005 also comes back as for "
                        + "a denied ACL or a folder somebody marked read-only.",
                        refused);
                }

                Thread.Sleep(1);
            }
        }
    }

    private static bool SomebodyIsStillReading(IOException refused) =>
        refused.HResult is AccessDenied or SharingViolation;
}
