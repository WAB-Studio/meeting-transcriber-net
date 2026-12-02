using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Services;

public sealed class ThemeService(ThemeChoice choice) : IThemeService
{
    public AppTheme Theme { get; private set; } = choice.Read();

    public void Choose(AppTheme theme)
    {
        Theme = theme;
        Apply(App.MainWindow);
        choice.Write(theme);
    }

    public void Apply(Window window)
    {
        ((FrameworkElement)window.Content).RequestedTheme = Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        // The title bar is drawn outside the content, so the content's theme does not reach it.
        window.AppWindow.TitleBar.PreferredTheme = Theme switch
        {
            AppTheme.Light => TitleBarTheme.Light,
            AppTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }
}
