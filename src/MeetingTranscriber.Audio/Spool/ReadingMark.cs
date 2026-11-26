using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Audio.Spool;

// Held, shared, while a spool folder is being read (a listing, a keep, an export), so a discard
// never removes blocks underneath a reader. A mark that cannot be written only loses that guard.
public sealed class ReadingMark : IDisposable
{
    public const string FileName = RecordingFiles.ReadingMark;

    private readonly FileStream? held;

    private ReadingMark(FileStream? held) => this.held = held;

    public static bool IsHeldIn(DirectoryInfo folder) => HeldMark.IsHeldIn(HeldMark.In(folder, FileName));

    public static ReadingMark Take(DirectoryInfo folder)
    {
        try
        {
            return new ReadingMark(HeldMark.Join(HeldMark.In(folder, FileName)));
        }
        catch (DirectoryNotFoundException gone)
        {
            throw new AudioCaptureException(
                $"There is no folder at '{folder.FullName}', so there is no recording in it to read.", gone);
        }
        catch (Exception wouldNotTakeIt) when (wouldNotTakeIt is IOException or UnauthorizedAccessException)
        {
            return new ReadingMark(null);
        }
    }

    public void Dispose() => held?.Dispose();
}
