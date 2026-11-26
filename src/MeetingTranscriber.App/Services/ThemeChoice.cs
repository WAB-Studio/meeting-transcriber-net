namespace MeetingTranscriber.App.Services;

public enum AppTheme
{
    System = 1,

    Light = 2,

    Dark = 3,
}

public sealed class ThemeChoice
{
    public ThemeChoice(FileInfo location)
    {
        ArgumentNullException.ThrowIfNull(location);
        Location = location;
    }

    public FileInfo Location { get; }

    public static ThemeChoice OfThisUser() => new(new FileInfo(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MeetingTranscriber",
        "ui-theme")));

    public AppTheme Read()
    {
        try
        {
            return Location.Exists ? Parse(File.ReadAllText(Location.FullName)) : AppTheme.System;
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return AppTheme.System;
        }
    }

    public void Write(AppTheme theme)
    {
        Location.Directory?.Create();
        File.WriteAllText(Location.FullName, Tag(theme));
    }

    public static string Tag(AppTheme theme) => theme switch
    {
        AppTheme.System => "system",
        AppTheme.Light => "light",
        AppTheme.Dark => "dark",
        _ => throw new ArgumentOutOfRangeException(nameof(theme)),
    };

    public static AppTheme Parse(string? stored) => stored?.Trim().ToLowerInvariant() switch
    {
        "light" => AppTheme.Light,
        "dark" => AppTheme.Dark,
        _ => AppTheme.System,
    };
}
