using System.Runtime.CompilerServices;

namespace MeetingTranscriber.Testing;

public static class RepositoryTree
{
    public static DirectoryInfo Root { get; } = Resolve();

    public static DirectoryInfo Src { get; } = new(Path.Combine(Root.FullName, "src"));

    public static DirectoryInfo Tests { get; } = new(Path.Combine(Root.FullName, "tests"));

    public static FileInfo At(string relative) =>
        new(Path.Combine([Root.FullName, .. relative.Split(['/', '\\'])]));

    public static IReadOnlyList<FileInfo> SourceUnder(DirectoryInfo folder) =>
    [
        .. folder
            .EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Where(file => !IsUnderBinOrObj(folder, file))
            .OrderBy(file => file.FullName, StringComparer.Ordinal),
    ];

    private static bool IsUnderBinOrObj(DirectoryInfo folder, FileInfo file) => Path
        .GetRelativePath(folder.FullName, file.FullName)
        .Split(Path.DirectorySeparatorChar)
        .Any(part => part is "bin" or "obj");

    private static DirectoryInfo Resolve([CallerFilePath] string thisFile = "") => new(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..")));
}
