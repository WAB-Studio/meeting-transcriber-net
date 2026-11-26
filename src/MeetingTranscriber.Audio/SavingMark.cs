using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Audio;

public sealed class SavingMark : IDisposable
{
    public const string FileName = RecordingFiles.SavingMark;

    private readonly FileStream held;

    private SavingMark(FileStream held) => this.held = held;

    public static bool IsHeldIn(DirectoryInfo folder) => HeldMark.IsHeldIn(MarkIn(folder));

    public static SavingMark Take(DirectoryInfo folder)
    {
        var mark = MarkIn(folder);

        try
        {
            return new SavingMark(HeldMark.Take(mark));
        }
        catch (DirectoryNotFoundException gone)
        {
            throw new AudioCaptureException(
                $"There is no folder at '{folder.FullName}', so there is no recording in it to "
                + "save.", gone);
        }
        catch (Exception taken) when (taken is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"A save of the recording in '{folder.FullName}' could not be claimed: "
                + $"{taken.Message} A save holds a mark on the folder for as long as it lasts, "
                + "because two saves of one recording would read the same blocks into the same "
                + "meeting at the same time. If a save of it is already running, let that one "
                + "finish. This one is refused rather than started, and the blocks are "
                + "untouched.", taken);
        }
    }

    public void Dispose() => held.Dispose();

    private static FileInfo MarkIn(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return new FileInfo(Path.Combine(folder.FullName, FileName));
    }
}
