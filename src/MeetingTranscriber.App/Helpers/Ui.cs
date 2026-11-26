using System.Collections;

using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Helpers;

public static class Ui
{
    public static string Say(string text) => App.GetService<AppSession>().Text(text);

    public static Visibility Shown(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility Any(IEnumerable? items) => items?.GetEnumerator().MoveNext() == true ? Visibility.Visible : Visibility.Collapsed;
}
