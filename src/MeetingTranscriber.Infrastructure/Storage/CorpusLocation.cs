namespace MeetingTranscriber.Infrastructure.Storage;

public enum CorpusRefusal
{
    SettingSaysNothingUsable = 1,

    FolderDoesNotAnswer = 2,

    NoCorpusInTheFolder = 3,

    GoesWhenThePackageDoes = 4,
}

public sealed record CorpusFolder
{
    private CorpusFolder(string path, CorpusRefusal? refusal, bool holdsACorpus)
    {
        Path = path;
        Refusal = refusal;
        HoldsACorpus = holdsACorpus;
    }

    public string Path { get; }

    public CorpusRefusal? Refusal { get; }

    public bool HoldsACorpus { get; }

    public DirectoryInfo? Folder => Refusal is null ? new DirectoryInfo(Path) : null;

    internal static CorpusFolder Opens(DirectoryInfo folder, bool holdsACorpus) =>
        new(folder.FullName, null, holdsACorpus);

    internal static CorpusFolder Refused(CorpusRefusal refusal, string path) =>
        new(path, refusal, holdsACorpus: false);
}

public sealed class CorpusLocation
{
    public const string ApplicationFolderName = "MeetingTranscriber";

    public const string SettingName = "corpus-location";

    private const string SettingBeingWritten = SettingName + ".new";

    private const int LinksFollowed = 16;

    private readonly DirectoryInfo? _named;

    public CorpusLocation(FileInfo setting, DirectoryInfo fallback)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(fallback);

        Setting = setting;
        Fallback = fallback;
    }

    private CorpusLocation(DirectoryInfo named)
    {
        _named = named;
        Setting = new FileInfo(Path.Combine(named.FullName, SettingName));
        Fallback = named;
    }

    public FileInfo Setting { get; }

    public DirectoryInfo Fallback { get; }

    public static CorpusLocation OfThisUser() => Under(ApplicationHome.ProfileFolder());

    public static CorpusLocation Under(DirectoryInfo applicationFolder)
    {
        ArgumentNullException.ThrowIfNull(applicationFolder);

        return new CorpusLocation(
            new FileInfo(Path.Combine(applicationFolder.FullName, SettingName)),
            applicationFolder);
    }

    public static IReadOnlyList<string> ApplicationDataOfThisUser() =>
    [
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData"),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    ];

    public static string PackageContainerOfThisUser() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "Local", "Packages");

    public static bool GoesWhenThePackageDoes(string path) =>
        GoesWhenThePackageDoes(path, ApplicationDataOfThisUser());

    public static bool GoesWhenThePackageDoes(string path, IReadOnlyList<string> applicationData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(applicationData);

        return LeadsIntoApplicationData(
            Path.GetFullPath(path),
            applicationData,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            LinksFollowed);
    }

    public static CorpusLocation At(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new CorpusLocation(folder);
    }

    public static CorpusFolder Inspect(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        if (GoesWhenThePackageDoes(folder.FullName))
        {
            return CorpusFolder.Refused(CorpusRefusal.GoesWhenThePackageDoes, folder.FullName);
        }

        try
        {
            if (!Directory.Exists(folder.FullName))
            {
                return CorpusFolder.Refused(CorpusRefusal.FolderDoesNotAnswer, folder.FullName);
            }

            return CorpusDatabase.HoldsACorpus(folder)
                ? CorpusFolder.Opens(folder, holdsACorpus: true)
                : CorpusFolder.Refused(CorpusRefusal.NoCorpusInTheFolder, folder.FullName);
        }
        catch (Exception unanswered) when (
            unanswered is IOException or UnauthorizedAccessException)
        {
            return CorpusFolder.Refused(CorpusRefusal.FolderDoesNotAnswer, folder.FullName);
        }
    }

    public CorpusFolder Resolve() =>
        _named is { } named ? Inspect(named) : WhatTheSettingSays() ?? WhereTheFirstCorpusGoes();

    public void Choose(DirectoryInfo folder)
    {
        if (_named is not null)
        {
            throw new InvalidOperationException(
                "This location was built by At(folder) for one named folder and never reads or "
                + "writes a setting file, so there is nothing here for a choice to be recorded in.");
        }

        var inspected = Inspect(folder);
        if (inspected.Refusal is { } refusal)
        {
            throw new ArgumentException(
                $"'{inspected.Path}' cannot be recorded as where the corpus is: {refusal}.",
                nameof(folder));
        }

        Setting.Directory?.Create();

        var staging = Path.Combine(Setting.Directory?.FullName ?? ".", SettingBeingWritten);
        File.WriteAllText(staging, folder.FullName);
        File.Move(staging, Setting.FullName, overwrite: true);
    }

    private static bool LeadsIntoApplicationData(
        string full, IReadOnlyList<string> applicationData, HashSet<string> asked, int links)
    {
        foreach (var root in applicationData)
        {
            if (!string.IsNullOrWhiteSpace(root) && IsAtOrUnder(full, root))
            {
                return true;
            }
        }

        if (links == 0)
        {
            return false;
        }

        for (var step = new DirectoryInfo(full); step is not null; step = step.Parent)
        {
            if (LinkTargetOf(step) is { } target
                && asked.Add(Path.GetFullPath(target))
                && LeadsIntoApplicationData(
                    Path.GetFullPath(target), applicationData, asked, links - 1))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsAtOrUnder(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);

        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static string? LinkTargetOf(DirectoryInfo folder)
    {
        try
        {
            return folder.ResolveLinkTarget(returnFinalTarget: false)?.FullName;
        }
        catch (Exception unanswered) when (
            unanswered is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private CorpusFolder? WhatTheSettingSays()
    {
        string written;
        try
        {
            written = File.ReadAllText(Setting.FullName).Trim();
        }
        catch (Exception missing) when (
            missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception unreadable) when (
            unreadable is IOException or UnauthorizedAccessException)
        {
            return CorpusFolder.Refused(CorpusRefusal.SettingSaysNothingUsable, Setting.FullName);
        }

        if (!Path.IsPathFullyQualified(written))
        {
            return CorpusFolder.Refused(CorpusRefusal.SettingSaysNothingUsable, Setting.FullName);
        }

        try
        {
            return Inspect(new DirectoryInfo(written));
        }
        catch (ArgumentException)
        {
            return CorpusFolder.Refused(CorpusRefusal.SettingSaysNothingUsable, Setting.FullName);
        }
    }

    private CorpusFolder WhereTheFirstCorpusGoes()
    {
        if (GoesWhenThePackageDoes(Fallback.FullName))
        {
            return CorpusFolder.Refused(CorpusRefusal.GoesWhenThePackageDoes, Fallback.FullName);
        }

        try
        {
            return CorpusFolder.Opens(Fallback, CorpusDatabase.HoldsACorpus(Fallback));
        }
        catch (Exception unanswered) when (
            unanswered is IOException or UnauthorizedAccessException)
        {
            return CorpusFolder.Refused(CorpusRefusal.FolderDoesNotAnswer, Fallback.FullName);
        }
    }
}
