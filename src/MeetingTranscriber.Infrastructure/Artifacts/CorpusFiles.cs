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

    public static string PathFor(Guid meetingId, string name) =>
        $"{Meetings}/{meetingId}/{Named(name)}";

    public static string SpoolPathFor(Guid meetingId, string name) =>
        $"{Spool}/{meetingId}/{Named(name)}";

    public static DirectoryInfo SpoolFolderFor(DirectoryInfo root, Guid meetingId)
    {
        ArgumentNullException.ThrowIfNull(root);

        return new DirectoryInfo(Path.Combine(root.FullName, Spool, meetingId.ToString()));
    }

    public static DirectoryInfo SpoolRootIn(DirectoryInfo root)
    {
        ArgumentNullException.ThrowIfNull(root);

        return new DirectoryInfo(Path.Combine(root.FullName, Spool));
    }

    public static FileInfo Locate(DirectoryInfo root, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        return new FileInfo(Path.Combine(root.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    public static string RelativePathOf(DirectoryInfo root, FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(file);

        return Path.GetRelativePath(root.FullName, file.FullName).Replace('\\', '/');
    }

    public static bool IsUnfinished(string relativePath) =>
        relativePath is not null
        && relativePath.EndsWith(UnfinishedSuffix, StringComparison.OrdinalIgnoreCase);

    public static bool IsSuperseded(string relativePath) =>
        relativePath is not null
        && relativePath.EndsWith(SupersededSuffix, StringComparison.OrdinalIgnoreCase);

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
        ArgumentNullException.ThrowIfNull(aside);

        if (aside.Directory is not { } folder || !IsSuperseded(aside.Name))
        {
            return null;
        }

        var named = aside.Name[..^SupersededSuffix.Length];
        var token = named.LastIndexOf('.');

        return token > 0 && Guid.TryParseExact(named[(token + 1)..], "N", out _)
            ? new FileInfo(Path.Combine(folder.FullName, named[..token]))
            : null;
    }

    public static void EnsureBelongsTo(Guid meetingId, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        if (relativePath.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"'{relativePath}' is a Windows path. A stored path separates with '/' on every machine.",
                nameof(relativePath));
        }

        if (Path.IsPathRooted(relativePath)
            || relativePath.Split('/').Any(part => part is "" or "." or ".."))
        {
            throw new ArgumentException(
                $"'{relativePath}' is not a path inside the corpus.", nameof(relativePath));
        }

        if (IsUnfinished(relativePath))
        {
            throw new ArgumentException(
                $"'{relativePath}' ends in '{UnfinishedSuffix}', which names a write that never finished.",
                nameof(relativePath));
        }

        if (IsSuperseded(relativePath))
        {
            throw new ArgumentException(
                $"'{relativePath}' ends in '{SupersededSuffix}', which names the copy a replace "
                + "moved out of the way.",
                nameof(relativePath));
        }

        var mine = $"{Meetings}/{meetingId}/";
        var spooled = $"{Spool}/{meetingId}/";
        if (!relativePath.StartsWith(mine, StringComparison.Ordinal)
            && !relativePath.StartsWith(spooled, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"'{relativePath}' is not under '{mine}' or '{spooled}', so nothing that walks "
                + $"meeting {meetingId} would find it.",
                nameof(relativePath));
        }
    }

    public static string Sha256Of(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        using var stream = file.OpenRead();
        return Sha256Of(stream);
    }

    public static string Sha256Of(Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return Convert.ToHexStringLower(SHA256.HashData(content));
    }

    private static string[] Segments(string relativePath) => relativePath.Split('/');

    private static string Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name;
    }

    private static FileInfo Beside(FileInfo destination, string suffix)
    {
        ArgumentNullException.ThrowIfNull(destination);

        return new FileInfo($"{destination.FullName}.{Guid.NewGuid():n}{suffix}");
    }
}
