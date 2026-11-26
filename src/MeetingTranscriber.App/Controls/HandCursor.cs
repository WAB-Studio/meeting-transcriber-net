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

    // ProtectedCursor is protected on UIElement, so a style can give a control the hand only through reflection.
    private static readonly PropertyInfo Cursor =
        typeof(UIElement).GetProperty("ProtectedCursor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

    private static readonly InputSystemCursor Hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);

    public static bool GetIsShown(DependencyObject element) =>
        (bool)element.GetValue(IsShownProperty);

    public static void SetIsShown(DependencyObject element, bool value) =>
        element.SetValue(IsShownProperty, value);

    private static void OnIsShownChanged(DependencyObject element, DependencyPropertyChangedEventArgs e) =>
        Cursor.SetValue(element, (bool)e.NewValue ? Hand : null);
}
