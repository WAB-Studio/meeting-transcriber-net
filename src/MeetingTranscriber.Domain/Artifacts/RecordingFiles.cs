namespace MeetingTranscriber.Domain.Artifacts;

public enum SpoolFile
{
    Unknown = 0,

    Blocks = 1,

    Manifest = 2,

    Changes = 3,

    Audio = 4,

    Mark = 5,

    Pauses = 6,
}

public static class RecordingFiles
{
    public const string Manifest = "manifest.json";

    public const string Changes = "changes.jsonl";

    public const string Pauses = "pauses.jsonl";

    public const string Audio = "audio.wav";

    public const string BlocksExtension = ".blocks";

    public const string PlaybackExtension = ".wav";

    public const string CaptureMark = "capture.mark";

    public const string ReadingMark = "reading.mark";

    public const string SavingMark = "saving.mark";

    public const string UnfinishedSuffix = ".partial";

    public const string BeingRemovedPrefix = ".removing-";

    public static SpoolFile Classify(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        if (Named(fileName, Audio))
        {
            return SpoolFile.Audio;
        }

        if (Named(fileName, Manifest))
        {
            return SpoolFile.Manifest;
        }

        if (Named(fileName, Changes))
        {
            return SpoolFile.Changes;
        }

        if (Named(fileName, Pauses))
        {
            return SpoolFile.Pauses;
        }

        if (Named(fileName, CaptureMark) || Named(fileName, ReadingMark) || Named(fileName, SavingMark))
        {
            return SpoolFile.Mark;
        }

        if (Ends(fileName, BlocksExtension))
        {
            return SpoolFile.Blocks;
        }

        return Ends(fileName, PlaybackExtension) ? SpoolFile.Audio : SpoolFile.Unknown;
    }

    private static bool Named(string fileName, string name) =>
        fileName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool Ends(string fileName, string extension) =>
        fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
