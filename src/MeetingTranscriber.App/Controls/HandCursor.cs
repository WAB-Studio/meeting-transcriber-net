using System.Reflection;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml;

namespace MeetingTranscriber.App.Controls;

public static class HandCursor
{
    public static readonly DependencyProperty IsShownProperty = DependencyProperty.RegisterAttached(
        "IsShown",
        typeof(bool),
        typeof(HandCursor),
        new PropertyMetadata(false, OnIsShownChanged));

    private static readonly PropertyInfo? Cursor =
        typeof(UIElement).GetProperty(
            "ProtectedCursor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly InputSystemCursor Hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);

    public static bool GetIsShown(DependencyObject element) =>
        (bool)element.GetValue(IsShownProperty);

    public static void SetIsShown(DependencyObject element, bool value) =>
        element.SetValue(IsShownProperty, value);

    private static void OnIsShownChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not UIElement shown || Cursor is not { CanWrite: true } cursor)
        {
            return;
        }

        cursor.SetValue(
            shown,
            (bool)e.NewValue ? Hand : null);
    }
}
