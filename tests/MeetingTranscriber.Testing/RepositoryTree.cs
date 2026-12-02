using System.Runtime.CompilerServices;

namespace MeetingTranscriber.Testing;

public static class RepositoryTree
{
    public static DirectoryInfo Tests { get; } = Resolve();

    private static DirectoryInfo Resolve([CallerFilePath] string thisFile = "") => new(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..")));
}
