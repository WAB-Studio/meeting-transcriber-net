namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class ApplicationHome
{
    private const string Switch = "--home";

    public const string ReportName = "resolved-home";

    private ApplicationHome(DirectoryInfo folder, bool asked)
    {
        Folder = folder;
        Asked = asked;
        Corpus = CorpusLocation.Under(folder);
        ClaudeCode = ClaudeCodeLocation.Under(folder);
    }

    public bool Asked { get; }

    public DirectoryInfo Folder { get; }

    public CorpusLocation Corpus { get; }

    public ClaudeCodeLocation ClaudeCode { get; }

    public static ApplicationHome OfThisUser() => Under(ProfileFolder());

    public static DirectoryInfo ProfileFolder() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        CorpusLocation.ApplicationFolderName));

    public static ApplicationHome Under(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new ApplicationHome(folder, asked: false);
    }

    public static ApplicationHome FromLaunch(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return OfThisUser();
        }

        var found = System.Text.RegularExpressions.Regex.Match(
            arguments, @"(^|\s)" + Switch + @"(?=\s|$)");
        if (!found.Success)
        {
            return OfThisUser();
        }

        var after = arguments[(found.Index + found.Length)..].TrimStart();
        string path;
        if (after.StartsWith('"'))
        {
            var close = after.IndexOf('"', 1);
            path = close < 0 ? string.Empty : after[1..close];
        }
        else
        {
            var space = after.IndexOf(' ', StringComparison.Ordinal);
            path = space < 0 ? after : after[..space];
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException(
                $"The launch line has {Switch} and no fully qualified folder after it: {arguments}",
                nameof(arguments));
        }

        return new ApplicationHome(new DirectoryInfo(path), asked: true);
    }

    public void ReportIfAsked()
    {
        if (Asked)
        {
            Folder.Create();
            File.WriteAllText(Report.FullName, Folder.FullName);
        }
    }

    public FileInfo Report => new(Path.Combine(Folder.FullName, ReportName));

    public void ForgetReport() => File.Delete(Report.FullName);

    public bool HasBeenReported()
    {
        var report = Report;
        report.Refresh();
        if (!report.Exists)
        {
            return false;
        }

        try
        {
            return string.Equals(File.ReadAllText(report.FullName), Folder.FullName, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static string LaunchArgumentsFor(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return $"{Switch} \"{folder.FullName}\"";
    }
}
