using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using Windows.Foundation;

namespace MeetingTranscriber.App.Controls;

public sealed partial class WrappingRow : Panel
{
    private double _brokeAt = double.PositiveInfinity;

    public double HorizontalGap { get; set; }

    public double VerticalGap { get; set; }

    protected override Size MeasureOverride(Size available)
    {
        // The width is passed on, so a child that wraps itself (a row of chips inside this one) wraps
        // here too rather than running past the edge on one line.
        var room = new Size(available.Width, double.PositiveInfinity);
        _brokeAt = available.Width;
        var line = 0d;
        var lineHeight = 0d;
        var width = 0d;
        var height = 0d;

        foreach (var child in Children)
        {
            child.Measure(room);
            var wanted = child.DesiredSize;

            if (line > 0 && line + HorizontalGap + wanted.Width > available.Width)
            {
                width = Math.Max(width, line);
                height += lineHeight + (height > 0 ? VerticalGap : 0);
                line = 0;
                lineHeight = 0;
            }

            line += (line > 0 ? HorizontalGap : 0) + wanted.Width;
            lineHeight = Math.Max(lineHeight, wanted.Height);
        }

        width = Math.Max(width, line);
        height += lineHeight + (height > 0 ? VerticalGap : 0);

        return new Size(
            double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width),
            height);
    }

    protected override Size ArrangeOverride(Size given)
    {
        var room = double.IsInfinity(_brokeAt) ? given.Width : _brokeAt;
        var x = 0d;
        var y = 0d;
        var lineHeight = 0d;

        foreach (var child in Children)
        {
            var wanted = child.DesiredSize;

            if (x > 0 && x + HorizontalGap + wanted.Width > room)
            {
                x = 0;
                y += lineHeight + VerticalGap;
                lineHeight = 0;
            }

            x += x > 0 ? HorizontalGap : 0;
            child.Arrange(new Rect(x, y, wanted.Width, wanted.Height));
            x += wanted.Width;
            lineHeight = Math.Max(lineHeight, wanted.Height);
        }

        return given;
    }
}
