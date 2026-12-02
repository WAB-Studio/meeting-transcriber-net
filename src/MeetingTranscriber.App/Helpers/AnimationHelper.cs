using System.Runtime.CompilerServices;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;

using Windows.UI.ViewManagement;

namespace MeetingTranscriber.App.Helpers;

internal static class AnimationHelper
{
    private static readonly UISettings TheseSettings = new();

    private static readonly ConditionalWeakTable<FrameworkElement, Heading> Headings = new();

    private sealed class Heading
    {
        public bool Arriving { get; set; }

        public Storyboard? Moving { get; set; }
    }

    private static Movement Now => new(TheseSettings.AnimationsEnabled);

    public static void ArriveOrLeave(FrameworkElement element, bool arriving, Move move) =>
        Animate(element, arriving, Now.Milliseconds(move), wide: false);

    public static void Widen(FrameworkElement element, bool arriving) =>
        Animate(element, arriving, Now.Milliseconds(Move.EnteringOrLeaving), wide: true);

    public static void Put(FrameworkElement element, bool showing)
    {
        HeadFor(element, showing);
        Settle(element, showing);
    }

    public static bool IsShowing(FrameworkElement element) =>
        Headings.TryGetValue(element, out var heading) ? heading.Arriving : element.Visibility == Visibility.Visible;

    // Grows MaxHeight (or MaxWidth) from nothing to the measured size while it fades, or the reverse.
    private static void Animate(FrameworkElement element, bool arriving, int milliseconds, bool wide)
    {
        var heading = HeadFor(element, arriving);

        if (milliseconds == 0)
        {
            Settle(element, arriving);
            return;
        }

        element.MaxHeight = element.MaxWidth = double.PositiveInfinity;
        element.Opacity = arriving ? 0 : 1;
        element.Visibility = Visibility.Visible;
        element.UpdateLayout();

        var full = wide ? element.ActualWidth : element.ActualHeight;
        if (full <= 0)
        {
            Settle(element, arriving);
            return;
        }

        var moving = new Storyboard
        {
            Children =
            {
                Along(element, wide ? nameof(FrameworkElement.MaxWidth) : nameof(FrameworkElement.MaxHeight), arriving ? 0 : full, arriving ? full : 0, arriving, milliseconds),
                Along(element, nameof(UIElement.Opacity), arriving ? 0 : 1, arriving ? 1 : 0, arriving, milliseconds),
            },
        };

        moving.Completed += (_, _) =>
        {
            if (!ReferenceEquals(heading.Moving, moving))
            {
                return;
            }

            heading.Moving = null;
            moving.Stop();
            Settle(element, arriving);
        };

        heading.Moving = moving;
        moving.Begin();
    }

    private static DoubleAnimation Along(FrameworkElement element, string property, double from, double to, bool arriving, int milliseconds)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = arriving ? EasingMode.EaseOut : EasingMode.EaseIn },
        };

        Storyboard.SetTarget(animation, element);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    private static Heading HeadFor(FrameworkElement element, bool arriving)
    {
        var heading = Headings.GetOrCreateValue(element);
        heading.Moving?.Stop();
        heading.Moving = null;
        heading.Arriving = arriving;
        return heading;
    }

    private static void Settle(FrameworkElement element, bool arriving)
    {
        element.MaxHeight = double.PositiveInfinity;
        element.MaxWidth = double.PositiveInfinity;
        element.Opacity = arriving ? 1 : 0;
        element.Visibility = arriving ? Visibility.Visible : Visibility.Collapsed;
    }
}
