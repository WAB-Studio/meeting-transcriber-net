using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Helpers;

public static class Ui
{
    public static string Say(UiText text) => App.GetService<AppSession>().Text(text);

    public static Visibility Shown(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
}
