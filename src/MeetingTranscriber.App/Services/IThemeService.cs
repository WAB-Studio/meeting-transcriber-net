using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Services;

public interface IThemeService
{
    AppTheme Theme { get; }

    void Choose(AppTheme theme);

    void Apply(Window window);
}
