using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Audio;

public sealed class ReadingMark : IDisposable
{
    public const string FileName = RecordingFiles.ReadingMark;

    private readonly FileStream? held;

    private ReadingMark(FileStream? held) => this.held = held;

    public static bool IsHeldIn(DirectoryInfo folder) => HeldMark.IsHeldIn(MarkIn(folder));

    public static ReadingMark Take(DirectoryInfo folder)
    {
        var mark = MarkIn(folder);

        try
        {
            return new ReadingMark(HeldMark.Join(mark));
        }
        catch (DirectoryNotFoundException gone)
        {
            throw new AudioCaptureException(
                $"There is no folder at '{folder.FullName}', so there is no recording in it to "
                + "read.", gone);
        }
        catch (Exception wouldNotTakeIt) when (
            wouldNotTakeIt is IOException or UnauthorizedAccessException)
        {
            return new ReadingMark(null);
        }
    }

    public void Dispose() => held?.Dispose();

    private static FileInfo MarkIn(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return new FileInfo(Path.Combine(folder.FullName, FileName));
    }
}
