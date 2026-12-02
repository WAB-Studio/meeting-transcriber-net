using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MeetingTranscriber.UiProbe;

// A PNG of a screen as the desktop shows it, popups included: a copy of the desktop's pixels, not
// a print of the window, which misses lists, flyouts and tooltips. A window whose tree is complete
// can still copy as a title bar over black while its content composes (measured), so the client
// area is checked for content before the copy is accepted.
internal static class WindowPicture
{
    private static readonly TimeSpan ToDraw = TimeSpan.FromSeconds(10);

    internal static (byte[] Png, string Size) Capture(AutomationElement window, IReadOnlyList<IntPtr> popups)
    {
        var handle = AppWindows.Handle(window);

        if (!Native.GetWindowRect(handle, out var rect) || rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ProbeException($"The window \"{ElementWords.Name(window)}\" has no size to photograph.");
        }

        var area = CoveringArea(rect, popups);
        var inside = ToPicture(ClientArea(handle, rect, window), rect, area);

        var pixels = Poll.Until(ToDraw, () =>
        {
            var taken = Copy(area);
            return HasContent(taken, area.Width, inside) ? taken : null;
        }) ?? throw new ProbeException(
            $"The desktop under \"{ElementWords.Name(window)}\" copied as nothing but a frame around "
            + $"one flat colour for {ToDraw.TotalSeconds:0} seconds. The window is minimised, "
            + "covered by something that is not part of the application, or it never drew.");

        // Bgr32, not Bgra32: a desktop copy has zero in every alpha byte.
        var picture = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, palette: null, pixels, area.Width * 4);

        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));

        using var encoded = new MemoryStream();
        png.Save(encoded);

        return (encoded.ToArray(), $"{area.Width}x{area.Height}");
    }

    // The screen grown to hold its popups, then clipped to the virtual desktop.
    private static Native.Rect CoveringArea(Native.Rect screen, IReadOnlyList<IntPtr> popups)
    {
        var area = screen;
        foreach (var popup in popups)
        {
            if (Native.GetWindowRect(popup, out var one) && one.Width > 0 && one.Height > 0)
            {
                area.Left = Math.Min(area.Left, one.Left);
                area.Top = Math.Min(area.Top, one.Top);
                area.Right = Math.Max(area.Right, one.Right);
                area.Bottom = Math.Max(area.Bottom, one.Bottom);
            }
        }

        var left = Native.GetSystemMetrics(Native.SmXVirtualScreen);
        var top = Native.GetSystemMetrics(Native.SmYVirtualScreen);

        area.Left = Math.Max(area.Left, left);
        area.Top = Math.Max(area.Top, top);
        area.Right = Math.Min(area.Right, left + Native.GetSystemMetrics(Native.SmCxVirtualScreen));
        area.Bottom = Math.Min(area.Bottom, top + Native.GetSystemMetrics(Native.SmCyVirtualScreen));

        return area.Width > 0 && area.Height > 0
            ? area
            : throw new ProbeException("The window is entirely off the desktop, so there is nothing to photograph.");
    }

    // The client area within the window's rectangle: the frame is the compositor's and always draws.
    private static Native.Rect ClientArea(IntPtr handle, Native.Rect rect, AutomationElement window)
    {
        var origin = default(Native.Point);
        if (!Native.GetClientRect(handle, out var client) || !Native.ClientToScreen(handle, ref origin))
        {
            throw new ProbeException($"The window \"{ElementWords.Name(window)}\" would not say where its inside is.");
        }

        var left = Math.Max(origin.X - rect.Left, 0);
        var top = Math.Max(origin.Y - rect.Top, 0);
        var inside = new Native.Rect
        {
            Left = left,
            Top = top,
            Right = Math.Min(left + client.Width, rect.Width),
            Bottom = Math.Min(top + client.Height, rect.Height),
        };

        return inside.Width > 0 && inside.Height > 0
            ? inside
            : throw new ProbeException($"The window \"{ElementWords.Name(window)}\" has no inside to photograph.");
    }

    // The client area in the picture's own pixels, clipped to it.
    private static Native.Rect ToPicture(Native.Rect inside, Native.Rect window, Native.Rect area)
    {
        var shifted = new Native.Rect
        {
            Left = Math.Max(inside.Left + window.Left - area.Left, 0),
            Top = Math.Max(inside.Top + window.Top - area.Top, 0),
            Right = Math.Min(inside.Right + window.Left - area.Left, area.Width),
            Bottom = Math.Min(inside.Bottom + window.Top - area.Top, area.Height),
        };

        return shifted.Width > 0 && shifted.Height > 0
            ? shifted
            : throw new ProbeException("The inside of the window is off the desktop, so there is nothing to photograph.");
    }

    private static bool HasContent(byte[] pixels, int width, Native.Rect inside)
    {
        var first = (inside.Top * width * 4) + (inside.Left * 4);

        for (var row = inside.Top; row < inside.Bottom; row++)
        {
            for (var column = inside.Left; column < inside.Right; column++)
            {
                var at = (row * width * 4) + (column * 4);
                if (pixels[at] != pixels[first] || pixels[at + 1] != pixels[first + 1] || pixels[at + 2] != pixels[first + 2])
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static byte[] Copy(Native.Rect area)
    {
        var desktop = Native.GetDC(IntPtr.Zero);
        var memory = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var replaced = IntPtr.Zero;

        try
        {
            if (desktop == IntPtr.Zero)
            {
                throw new ProbeException("Windows would not hand over a device context to draw into.");
            }

            memory = Native.CreateCompatibleDC(desktop);
            bitmap = Native.CreateCompatibleBitmap(desktop, area.Width, area.Height);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero)
            {
                throw new ProbeException($"There was no room for a {area.Width}x{area.Height} picture of the screen.");
            }

            replaced = Native.SelectObject(memory, bitmap);

            if (!Native.BitBlt(memory, 0, 0, area.Width, area.Height, desktop, area.Left, area.Top, Native.SrcCopy | Native.CaptureBlt))
            {
                throw new ProbeException(
                    $"Windows would not copy the desktop ({Marshal.GetLastWin32Error()}). A locked "
                    + "workstation or a secure desktop in front is the usual reason.");
            }

            // GDI will not read out a bitmap still selected into a device context.
            Native.SelectObject(memory, replaced);
            replaced = IntPtr.Zero;

            var header = new Native.BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<Native.BitmapInfoHeader>(),
                biWidth = area.Width,
                biHeight = -area.Height, // negative: rows top down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = Native.BI_RGB,
            };

            var pixels = new byte[area.Width * 4 * area.Height];
            var lines = Native.GetDIBits(memory, bitmap, 0, (uint)area.Height, pixels, ref header, Native.DIB_RGB_COLORS);

            if (lines != area.Height)
            {
                throw new ProbeException($"Only {lines} of {area.Height} rows of the screen came back.");
            }

            return pixels;
        }
        finally
        {
            if (replaced != IntPtr.Zero)
            {
                Native.SelectObject(memory, replaced);
            }

            if (bitmap != IntPtr.Zero)
            {
                Native.DeleteObject(bitmap);
            }

            if (memory != IntPtr.Zero)
            {
                Native.DeleteDC(memory);
            }

            if (desktop != IntPtr.Zero)
            {
                Native.ReleaseDC(IntPtr.Zero, desktop);
            }
        }
    }
}
