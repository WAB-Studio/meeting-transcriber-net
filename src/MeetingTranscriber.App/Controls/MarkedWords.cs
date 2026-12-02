using MeetingTranscriber.Processing.Rendering;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace MeetingTranscriber.App.Controls;

public static class MarkedWords
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(TranscriptLine), typeof(MarkedWords), new PropertyMetadata(null, OnLineChanged));

    public static TranscriptLine? GetLine(TextBlock words) => (TranscriptLine?)words.GetValue(LineProperty);

    public static void SetLine(TextBlock words, TranscriptLine? value) => words.SetValue(LineProperty, value);

    private static void OnLineChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        if (owner is not TextBlock said || e.NewValue is not TranscriptLine line)
        {
            return;
        }

        if (e.OldValue is null)
        {
            said.ActualThemeChanged += (_, _) =>
            {
                foreach (var corrected in said.Inlines.OfType<Hyperlink>())
                {
                    corrected.Foreground = Ink(said);
                }
            };
        }

        said.Inlines.Clear();
        var at = 0;

        foreach (var mark in line.Marks.OrderBy(mark => mark.Start))
        {
            if (mark.Length == 0 || mark.Start < at)
            {
                continue;
            }

            if (mark.Start > at)
            {
                said.Inlines.Add(new Run { Text = line.Text[at..mark.Start] });
            }

            var corrected = new Hyperlink { UnderlineStyle = UnderlineStyle.Single, Foreground = Ink(said) };
            corrected.Inlines.Add(new Run { Text = line.Text.Substring(mark.Start, mark.Length) });
            corrected.Click += (_, _) => ShowTheCorrection(said, corrected, mark);
            said.Inlines.Add(corrected);
            at = mark.Start + mark.Length;
        }

        if (at < line.Text.Length || said.Inlines.Count == 0)
        {
            said.Inlines.Add(new Run { Text = line.Text[at..] });
        }
    }

    private static void ShowTheCorrection(TextBlock said, Hyperlink corrected, CorrectionMark mark)
    {
        // A flyout is hosted outside the themed content, so it is told the theme the words are drawn in.
        var inside = new StackPanel { Spacing = 8, RequestedTheme = said.ActualTheme };

        foreach (var (label, words) in new[] { ("Meeting_TheWordBefore".GetLocalized(), mark.Before), ("Meeting_TheWordAfter".GetLocalized(), mark.After) })
        {
            var part = new StackPanel { Spacing = 2 };
            part.Children.Add(new TextBlock { Text = label, Style = Find<Style>(said, "TheCorrectionLabel") });
            part.Children.Add(new TextBlock { Text = words, Style = Find<Style>(said, "TheCorrectionWords") });
            inside.Children.Add(part);
        }

        var flyout = new Flyout
        {
            Content = inside,
            FlyoutPresenterStyle = Find<Style>(said, "TheCorrectionFlyout"),
            Placement = FlyoutPlacementMode.Bottom,
        };

        var at = corrected.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        flyout.ShowAt(said, new FlyoutShowOptions { Position = new Windows.Foundation.Point(at.X, at.Y + at.Height) });
    }

    private static T Find<T>(DependencyObject from, string key)
    {
        for (var at = from; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is FrameworkElement { Resources: var resources } && resources.TryGetValue(key, out var found))
            {
                return (T)found;
            }
        }

        return (T)Application.Current.Resources[key];
    }

    // A brush looked up in code resolves against the application's theme, not the element's, so the
    // ink is read from the theme dictionary the words are actually drawn in.
    private static Brush Ink(FrameworkElement said)
    {
        var theme = said.ActualTheme == ElementTheme.Dark ? "Dark" : "Default";

        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.ThemeDictionaries.TryGetValue(theme, out var themed)
                && themed is ResourceDictionary colours
                && colours.TryGetValue("InkBrush", out var ink))
            {
                return (Brush)ink;
            }
        }

        return (Brush)Application.Current.Resources["InkBrush"];
    }
}
