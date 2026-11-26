using System.Runtime.CompilerServices;

using MeetingTranscriber.Presentation;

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

    public static Movement Now => new(TheseSettings.AnimationsEnabled);

    public static void ArriveOrLeave(FrameworkElement element, bool arriving, Move move)
    {
        ArgumentNullException.ThrowIfNull(element);

        var heading = Headings.GetOrCreateValue(element);

        heading.Moving?.Stop();
        heading.Moving = null;
        heading.Arriving = arriving;

        var milliseconds = Now.Milliseconds(move);

        if (milliseconds == 0)
        {
            Settle(element, arriving);
            return;
        }

        element.MaxHeight = double.PositiveInfinity;
        element.Opacity = arriving ? 0 : 1;
        element.Visibility = Visibility.Visible;
        element.UpdateLayout();

        var full = element.ActualHeight;
        if (full <= 0)
        {
            Settle(element, arriving);
            return;
        }

        var travel = new DoubleAnimation
        {
            From = arriving ? 0 : full,
            To = arriving ? full : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase
            {
                EasingMode = arriving ? EasingMode.EaseOut : EasingMode.EaseIn,
            },
        };

        Storyboard.SetTarget(travel, element);
        Storyboard.SetTargetProperty(travel, nameof(FrameworkElement.MaxHeight));

        var fade = new DoubleAnimation
        {
            From = arriving ? 0 : 1,
            To = arriving ? 1 : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EasingFunction = new CubicEase
            {
                EasingMode = arriving ? EasingMode.EaseOut : EasingMode.EaseIn,
            },
        };

        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));

        Begin(element, heading, arriving, new Storyboard { Children = { travel, fade } });
    }

    public static void Widen(FrameworkElement element, bool arriving)
    {
        ArgumentNullException.ThrowIfNull(element);

        var heading = Headings.GetOrCreateValue(element);

        heading.Moving?.Stop();
        heading.Moving = null;
        heading.Arriving = arriving;

        var milliseconds = Now.Milliseconds(Move.EnteringOrLeaving);

        if (milliseconds == 0)
        {
            Settle(element, arriving);
            return;
        }

        element.MaxWidth = double.PositiveInfinity;
        element.Opacity = arriving ? 0 : 1;
        element.Visibility = Visibility.Visible;
        element.UpdateLayout();

        var full = element.ActualWidth;
        if (full <= 0)
        {
            Settle(element, arriving);
            return;
        }

        var travel = new DoubleAnimation
        {
            From = arriving ? 0 : full,
            To = arriving ? full : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase
            {
                EasingMode = arriving ? EasingMode.EaseOut : EasingMode.EaseIn,
            },
        };

        Storyboard.SetTarget(travel, element);
        Storyboard.SetTargetProperty(travel, nameof(FrameworkElement.MaxWidth));

        var fade = new DoubleAnimation
        {
            From = arriving ? 0 : 1,
            To = arriving ? 1 : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EasingFunction = new CubicEase
            {
                EasingMode = arriving ? EasingMode.EaseOut : EasingMode.EaseIn,
            },
        };

        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));

        Begin(element, heading, arriving, new Storyboard { Children = { travel, fade } });
    }

    public static void Fade(FrameworkElement element, bool arriving)
    {
        ArgumentNullException.ThrowIfNull(element);

        var heading = Headings.GetOrCreateValue(element);

        heading.Moving?.Stop();
        heading.Moving = null;
        heading.Arriving = arriving;

        var milliseconds = Now.Milliseconds(Move.EnteringOrLeaving);

        if (milliseconds == 0)
        {
            Settle(element, arriving);
            return;
        }

        element.Opacity = arriving ? 0 : 1;
        element.Visibility = Visibility.Visible;

        var fade = new DoubleAnimation
        {
            From = arriving ? 0 : 1,
            To = arriving ? 1 : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
            EasingFunction = new CubicEase
            {
                EasingMode = arriving ? EasingMode.EaseOut : EasingMode.EaseIn,
            },
        };

        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, nameof(UIElement.Opacity));

        Begin(element, heading, arriving, new Storyboard { Children = { fade } });
    }

    public static void Put(FrameworkElement element, bool showing)
    {
        ArgumentNullException.ThrowIfNull(element);

        var heading = Headings.GetOrCreateValue(element);

        heading.Moving?.Stop();
        heading.Moving = null;
        heading.Arriving = showing;

        Settle(element, showing);
    }

    private static void Begin(FrameworkElement element, Heading heading, bool arriving, Storyboard moving)
    {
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

    public static bool IsShowing(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        return Headings.TryGetValue(element, out var heading)
            ? heading.Arriving
            : element.Visibility == Visibility.Visible;
    }

    private static void Settle(FrameworkElement element, bool arriving)
    {
        element.MaxHeight = double.PositiveInfinity;
        element.MaxWidth = double.PositiveInfinity;
        element.Opacity = arriving ? 1 : 0;
        element.Visibility = arriving ? Visibility.Visible : Visibility.Collapsed;
    }
}
