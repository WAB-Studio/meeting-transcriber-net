using System.Runtime.CompilerServices;

namespace MeetingTranscriber.App.Tests;

// The App project is read as files: it targets WinUI and cannot be referenced from a net10.0 test.
internal static class AppSources
{
    private static readonly DirectoryInfo App = new(Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(Here())!, "..", "..", "src", "MeetingTranscriber.App")));

    public static IReadOnlyList<FileInfo> With(string extension)
    {
        return App
            .EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(file => string.Equals(file.Extension, extension, StringComparison.OrdinalIgnoreCase))
            .Where(file => !file.FullName.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => !file.FullName.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(file => file.FullName, StringComparer.Ordinal)
            .ToArray();
    }

    public static FileInfo At(string relative) =>
        new(Path.GetFullPath(Path.Combine(App.FullName, "..", relative)));

    private static string Here([CallerFilePath] string file = "") => file;
}
