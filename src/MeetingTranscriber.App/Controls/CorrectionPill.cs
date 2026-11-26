using MeetingTranscriber.Domain.Knowledge;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;

using Windows.Foundation;

namespace MeetingTranscriber.App.Controls;

internal static class CorrectionPill
{
    private static Popup? _open;

    public static void Dismiss()
    {
        if (_open is { } popup)
        {
            popup.IsOpen = false;
            _open = null;
        }
    }

    public static void OfferOver(TextBlock words, Style pill, string label, Action<string> chose)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(pill);
        ArgumentNullException.ThrowIfNull(chose);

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
