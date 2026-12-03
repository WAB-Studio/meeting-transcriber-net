using System.Collections;

using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Helpers;

public static class Ui
{
    public static Visibility Shown(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility Any(IEnumerable? items) => items?.GetEnumerator().MoveNext() == true ? Visibility.Visible : Visibility.Collapsed;

    public const double Step = 24;

    // One step in for each level a label is below the top.
    public static Thickness Indented(int depth) => new(depth * Step, 0, 0, 0);
}
