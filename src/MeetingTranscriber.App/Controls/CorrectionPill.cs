using System.Windows.Input;

using MeetingTranscriber.Domain.Knowledge;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;

using Windows.Foundation;

namespace MeetingTranscriber.App.Controls;

public static class CorrectionPill
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(CorrectionPill), new PropertyMetadata(null, OnCommandChanged));

    private static Popup? _open;

    public static ICommand? GetCommand(TextBlock words) => (ICommand?)words.GetValue(CommandProperty);

    public static void SetCommand(TextBlock words, ICommand? value) => words.SetValue(CommandProperty, value);

    private static void OnCommandChanged(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        if (owner is TextBlock words && e.OldValue is null)
        {
            OfferOver(
                words,
                (Style)Application.Current.Resources["PillButton"],
                "Meeting_CorrectThisWord".GetLocalized(),
                chosen => GetCommand(words)?.Execute(chosen));
        }
    }

    public static void Dismiss()
    {
        if (_open is { } popup)
        {
            popup.IsOpen = false;
            _open = null;
        }
    }

    private static void OfferOver(TextBlock words, Style pill, string label, Action<string> chose)
    {
        string? held = null;
        Popup? popup = null;

        void Hide()
        {
            held = null;

            if (popup is not null)
            {
                popup.IsOpen = false;

                if (ReferenceEquals(_open, popup))
                {
                    _open = null;
                }
            }
        }

        // Pressing it must not take the focus off the words: the selection is what it acts on.
        var press = new Button
        {
            Style = pill,
            Content = label,
            AllowFocusOnInteraction = false,
        };

        press.Click += (_, _) =>
        {
            var chosen = held;
            Hide();

            if (chosen is not null)
            {
                chose(chosen);
            }
        };

        words.SelectionChanged += (_, _) =>
        {
            held = Spellings.TrimToWords(words.SelectedText);

            if (held is null || words.XamlRoot is null)
            {
                Hide();
                return;
            }

            popup ??= new Popup
            {
                ShouldConstrainToRootBounds = true,
                Child = press,
            };

            Dismiss();
            popup.XamlRoot = words.XamlRoot;

            // A popup is hosted outside the themed content, so it is told the theme the words are drawn in.
            press.RequestedTheme = words.ActualTheme;

            var end = words.SelectionEnd.GetCharacterRect(LogicalDirection.Forward);
            var at = words.TransformToVisual(null).TransformPoint(new Point(end.X, end.Y + end.Height));

            popup.HorizontalOffset = at.X;
            popup.VerticalOffset = at.Y + 2;
            popup.IsOpen = true;
            _open = popup;
        };

        words.EffectiveViewportChanged += (_, _) =>
        {
            if (held is not null)
            {
                Hide();
            }
        };
        words.Unloaded += (_, _) => Hide();
    }
}
