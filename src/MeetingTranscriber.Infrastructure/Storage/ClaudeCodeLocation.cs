namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class ClaudeCodeLocation
{
    public const string SettingName = "claude-code-path";

    private const string SettingBeingWritten = SettingName + ".new";

    public ClaudeCodeLocation(FileInfo setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        Setting = setting;
    }

    public FileInfo Setting { get; }

    public static ClaudeCodeLocation OfThisUser() => Under(ApplicationHome.ProfileFolder());

    public static ClaudeCodeLocation Under(DirectoryInfo applicationFolder)
    {
        ArgumentNullException.ThrowIfNull(applicationFolder);
        return new(new FileInfo(Path.Combine(applicationFolder.FullName, SettingName)));
    }

    public FileInfo? Chosen()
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
            return null;
        }

        return Path.IsPathFullyQualified(written) ? new FileInfo(written) : null;
    }

    public void Choose(FileInfo executable)
    {
        ArgumentNullException.ThrowIfNull(executable);

        Setting.Directory?.Create();

        var staging = Path.Combine(Setting.Directory?.FullName ?? ".", SettingBeingWritten);
        File.WriteAllText(staging, executable.FullName);
        File.Move(staging, Setting.FullName, overwrite: true);
    }
}
