using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Audio.Spool;

// Held for as long as a capture writes the folder, so two recordings never write one folder and
// the launch sweep never takes a folder a press has just made.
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

    public static CaptureMark Take(DirectoryInfo folder)
    {
        try
        {
            return new CaptureMark(HeldMark.Take(HeldMark.In(folder, FileName)), folder);
        }
        catch (DirectoryNotFoundException gone)
        {
            throw new AudioCaptureException(
                $"There is no folder at '{folder.FullName}' to record into.", gone);
        }
        catch (Exception taken) when (taken is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"'{folder.FullName}' could not be claimed to record into: {taken.Message} If "
                + "something is already recording into it, let that one finish. Nothing was recorded.",
                taken);
        }
    }

    public void Dispose() => held.Dispose();
}
