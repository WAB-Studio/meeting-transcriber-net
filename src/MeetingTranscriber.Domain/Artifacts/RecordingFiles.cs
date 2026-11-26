namespace MeetingTranscriber.Domain.Artifacts;

public enum SpoolFile
{
    Unknown = 0,

    Blocks = 1,

    Card = 2,

    Changes = 3,

    Poured = 4,

    Mark = 5,

    Pauses = 6,
}

public static class RecordingFiles
{
    public const string Card = "manifest.json";

    public const string Changes = "changes.jsonl";

    public const string Pauses = "pauses.jsonl";

    public const string Recording = "audio.wav";

    public const string BlocksExtension = ".blocks";

    public const string PlaybackExtension = ".wav";

    public const string CaptureMark = "capture.mark";

    public const string ReadingMark = "reading.mark";

    public const string SavingMark = "saving.mark";

    public const string UnfinishedSuffix = ".partial";

    public const string BeingRemovedPrefix = ".removing-";

    public static SpoolFile WhatIsInASpoolFolder(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        if (Named(fileName, Recording))
        {
            return SpoolFile.Poured;
        }

        if (Named(fileName, Card))
        {
            return SpoolFile.Card;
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

        return Ends(fileName, PlaybackExtension) ? SpoolFile.Poured : SpoolFile.Unknown;
    }

    private static bool Named(string fileName, string name) =>
        fileName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool Ends(string fileName, string extension) =>
        fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
