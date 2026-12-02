using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Audio.Spool;

// Held while a finish writes a spool folder down into its meeting: it refuses a second save and
// tells every listing these blocks are not a recording somebody still has to decide about.
public sealed class SavingMark : IDisposable
{
    public const string FileName = RecordingFiles.SavingMark;

    private readonly FileStream held;

    private SavingMark(FileStream held) => this.held = held;

    public static bool IsHeldIn(DirectoryInfo folder) => HeldMark.IsHeldIn(HeldMark.In(folder, FileName));

    public static SavingMark Take(DirectoryInfo folder)
    {
        try
        {
            return new SavingMark(HeldMark.Take(HeldMark.In(folder, FileName)));
        }
        catch (DirectoryNotFoundException gone)
        {
            throw new AudioCaptureException(
                $"There is no folder at '{folder.FullName}', so there is no recording in it to save.", gone);
        }
        catch (Exception taken) when (taken is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"A save of the recording in '{folder.FullName}' could not be claimed: "
                + $"{taken.Message} If a save of it is already running, let that one finish. The "
                + "blocks are untouched.", taken);
        }
    }

    public void Dispose() => held.Dispose();
}
