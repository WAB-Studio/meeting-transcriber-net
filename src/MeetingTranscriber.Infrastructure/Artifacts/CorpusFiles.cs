using System.Security.Cryptography;

using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public static class CorpusFiles
{
    public const string Meetings = "meetings";

    public const string Spool = "spool";

    public const string UnfinishedSuffix = RecordingFiles.UnfinishedSuffix;

    public const string SupersededSuffix = ".superseded";

    public static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    public static string PathFor(Guid meetingId, string name) => $"{Meetings}/{meetingId}/{name}";

    public static DirectoryInfo SpoolFolderFor(DirectoryInfo root, Guid meetingId) =>
        new(Path.Combine(root.FullName, Spool, meetingId.ToString()));

    public static DirectoryInfo SpoolRootIn(DirectoryInfo root) => new(Path.Combine(root.FullName, Spool));

    // Stored paths separate with '/' on every machine.
    public static FileInfo Locate(DirectoryInfo root, string relativePath) =>
        new(Path.Combine(root.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    public static string RelativePathOf(DirectoryInfo root, FileInfo file) =>
        Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/');

    public static bool IsUnfinished(string relativePath) =>
        relativePath.EndsWith(UnfinishedSuffix, StringComparison.OrdinalIgnoreCase);

    internal static bool IsBeingRemoved(string relativePath)
    {
        var parts = Segments(relativePath);
        return parts.Length >= 3
            && string.Equals(parts[0], Spool, StringComparison.Ordinal)
            && parts[1].StartsWith(RecordingFiles.BeingRemovedPrefix, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? NameInASpoolFolder(string relativePath)
    {
        var parts = Segments(relativePath);
        return parts.Length == 3 && string.Equals(parts[0], Spool, StringComparison.Ordinal)
            ? parts[2]
            : null;
    }

    public static FileInfo UnfinishedBeside(FileInfo destination) =>
        Beside(destination, UnfinishedSuffix);

    internal static FileInfo SupersededBeside(FileInfo destination) =>
        Beside(destination, SupersededSuffix);

    internal static FileInfo? DestinationOfSuperseded(FileInfo aside)
    {
        if (aside.Directory is not { } folder || !aside.Name.EndsWith(SupersededSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // A superseded copy is named <destination>.<guid N>.superseded; anything else is not ours.
        var named = aside.Name[..^SupersededSuffix.Length];
        var token = named.LastIndexOf('.');

        return token > 0 && Guid.TryParseExact(named[(token + 1)..], "N", out _)
            ? new FileInfo(Path.Combine(folder.FullName, named[..token]))
            : null;
    }

    public static string Sha256Of(FileInfo file)
    {
        using var stream = file.OpenRead();
        return Sha256Of(stream);
    }

    public static string Sha256Of(Stream content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private static string[] Segments(string relativePath) => relativePath.Split('/');

    private static FileInfo Beside(FileInfo destination, string suffix) =>
        new($"{destination.FullName}.{Guid.NewGuid():n}{suffix}");
}
