namespace MeetingTranscriber.App.Helpers;

public readonly record struct PixelRect(int X, int Y, int Width, int Height);

public static class CaptionStrip
{
    public static double? ReservedWidth(double insetInPixels, double scale)
    {
        if (!double.IsFinite(insetInPixels) || !double.IsFinite(scale) || scale <= 0 || insetInPixels < 0)
        {
            return null;
        }

        var units = insetInPixels / scale;

        return double.IsFinite(units) ? units : null;
    }

    public static IReadOnlyList<PixelRect> For(
        double scale,
        double windowWidth,
        double barBottom,
        (double Left, double Right)? back,
        double rightInset)
    {
        var right = Pixels(windowWidth, scale) - Pixels(Math.Max(0, rightInset), scale);
        var height = Pixels(barBottom, scale);

        if (right <= 0 || height <= 0)
        {
            return [];
        }

        if (back is not { } button)
        {
            return [new PixelRect(0, 0, right, height)];
        }

        var from = Math.Clamp(Pixels(button.Left, scale), 0, right);
        var to = Math.Clamp(Pixels(button.Right, scale), from, right);
        var strips = new List<PixelRect>(2);

        if (from > 0)
        {
            strips.Add(new PixelRect(0, 0, from, height));
        }

        if (right > to)
        {
            strips.Add(new PixelRect(to, 0, right - to, height));
        }

        return strips;
    }

    private static int Pixels(double units, double scale) => (int)Math.Round(units * scale, MidpointRounding.AwayFromZero);
}
