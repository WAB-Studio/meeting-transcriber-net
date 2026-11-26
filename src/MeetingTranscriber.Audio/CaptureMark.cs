using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Audio;

public sealed class CaptureMark : IDisposable
{
    public const string FileName = RecordingFiles.CaptureMark;

    private readonly FileStream held;

    private CaptureMark(FileStream held, DirectoryInfo folder)
    {
        this.held = held;
        Folder = folder;
    }

    public DirectoryInfo Folder { get; }

    public static bool IsHeldIn(DirectoryInfo folder) => HeldMark.IsHeldIn(MarkIn(folder));

    public static CaptureMark Take(DirectoryInfo folder)
    {
        var mark = MarkIn(folder);

        try
        {
            return new CaptureMark(HeldMark.Take(mark), folder);
        }
        catch (DirectoryNotFoundException gone)
        {
            throw new AudioCaptureException(
                $"There is no folder at '{folder.FullName}' to record into.", gone);
        }
        catch (Exception taken) when (taken is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"'{folder.FullName}' could not be claimed to record into: {taken.Message} A "
                + "capture holds a mark on the folder for as long as it lasts, because two "
                + "recordings writing one folder would each be half a meeting. If something is "
                + "already recording into it, let that one finish. This one is refused rather "
                + "than started, and nothing was recorded.",
                taken);
        }
    }

    public void Dispose() => held.Dispose();

    private static FileInfo MarkIn(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return new FileInfo(Path.Combine(folder.FullName, FileName));
    }
}
