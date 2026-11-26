using System.Runtime.InteropServices;

namespace MeetingTranscriber.UiProbe;

// The person's real mouse, through the input queue: UI Automation has no hover, cursor or drag.
// Absolute moves over the virtual desktop in physical pixels (the process is per-monitor aware).
internal static class Pointer
{
    private static readonly (string Name, int Id)[] Cursors =
    [
        ("arrow", 32512),
        ("ibeam", 32513),
        ("wait", 32514),
        ("cross", 32515),
        ("hand", 32649),
        ("sizeall", 32646),
        ("sizenwse", 32642),
        ("sizenesw", 32643),
        ("sizewe", 32644),
        ("sizens", 32645),
        ("no", 32648),
        ("appstarting", 32650),
    ];

    internal static void MoveTo(int x, int y) => Send(Native.MouseMove | Native.MouseAbsolute | Native.MouseVirtualDesk, x, y);

    internal static void Press() => Send(Native.MouseLeftDown, 0, 0);

    internal static void Release() => Send(Native.MouseLeftUp, 0, 0);

    // A system cursor name, `another (0x…)`, or `hidden`.
    internal static (string Name, int X, int Y) Cursor()
    {
        var info = new Native.CursorInfo { cbSize = Marshal.SizeOf<Native.CursorInfo>() };
        if (!Native.GetCursorInfo(ref info))
        {
            throw new ProbeException($"Windows would not say which cursor is showing ({Marshal.GetLastWin32Error()}).");
        }

        var (x, y) = (info.ptScreenPos.X, info.ptScreenPos.Y);
        if ((info.flags & Native.CursorShowing) == 0)
        {
            return ("hidden", x, y);
        }

        foreach (var (name, id) in Cursors)
        {
            if (Native.LoadCursor(IntPtr.Zero, new IntPtr(id)) == info.hCursor)
            {
                return (name, x, y);
            }
        }

        return ($"another (0x{info.hCursor:X})", x, y);
    }

    private static void Send(uint flags, int x, int y)
    {
        var left = Native.GetSystemMetrics(Native.SmXVirtualScreen);
        var top = Native.GetSystemMetrics(Native.SmYVirtualScreen);
        var width = Native.GetSystemMetrics(Native.SmCxVirtualScreen);
        var height = Native.GetSystemMetrics(Native.SmCyVirtualScreen);

        var absolute = (flags & Native.MouseAbsolute) != 0;
        Native.Input[] one =
        [
            new()
            {
                Type = Native.InputMouse,
                Union = new Native.InputUnion
                {
                    Mouse = new Native.MouseInput
                    {
                        dx = absolute ? Normalise(x - left, width) : 0,
                        dy = absolute ? Normalise(y - top, height) : 0,
                        dwFlags = flags,
                    },
                },
            },
        ];

        if (Native.SendInput(1, one, Native.InputSize) != 1)
        {
            throw new ProbeException(
                $"Windows would not take the pointer ({Marshal.GetLastWin32Error()}). Something has "
                + "the input queue: a UAC prompt, a locked workstation, or an application running "
                + "higher than this one.");
        }
    }

    // To the 0..65535 an absolute move takes, at the pixel's middle so it reads back the same.
    private static int Normalise(int pixel, int span) => (int)((((long)pixel * 2) + 1) * 65536 / (span * 2L));
}
