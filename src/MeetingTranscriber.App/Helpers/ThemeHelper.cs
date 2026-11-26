using MeetingTranscriber.Presentation;

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Helpers;

internal static class ThemeHelper
{
    internal static void Apply(Window window, AppTheme theme)
    {
        if (window.Content is FrameworkElement content)
        {
            content.RequestedTheme = theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                AppTheme.System => ElementTheme.Default,
                _ => throw new ArgumentOutOfRangeException(nameof(theme)),
            };
        }

        window.AppWindow.TitleBar.PreferredTheme = theme switch
        {
            AppTheme.Light => TitleBarTheme.Light,
            AppTheme.Dark => TitleBarTheme.Dark,
            AppTheme.System => TitleBarTheme.UseDefaultAppMode,
            _ => throw new ArgumentOutOfRangeException(nameof(theme)),
        };
    }
}
