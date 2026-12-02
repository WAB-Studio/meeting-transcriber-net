using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Infrastructure.Artifacts;

namespace MeetingTranscriber.Testing;

public static class FolderSnapshot
{
    public static IReadOnlyList<string> Of(DirectoryInfo folder) =>
    [
        .. folder.GetFiles()
            .Select(file => $"{file.Name} {Hashed(file)}")
            .Order(StringComparer.Ordinal),
    ];

    public static bool BeingSaved(DirectoryInfo folder) =>
        File.Exists(Path.Combine(folder.FullName, RecordingFiles.SavingMark));

    public static bool BeingRead(DirectoryInfo folder) =>
        File.Exists(Path.Combine(folder.FullName, RecordingFiles.ReadingMark));

    private static string Hashed(FileInfo file)
    {
        using var content = file.Open(
            FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        return CorpusFiles.Sha256Of(content);
    }
}
