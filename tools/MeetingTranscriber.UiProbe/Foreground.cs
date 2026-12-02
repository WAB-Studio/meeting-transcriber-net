using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// Keeps the screen in front and topmost while the probe has it open: pictures are copies of the
// desktop, and a covered window cannot be pressed into. SetForegroundWindow is refused to a process
// not already in front, so three ways are tried and each read back; a popup of the screen in front
// counts as the screen, since taking focus back would dismiss it.
internal static class Foreground
{
    private static readonly TimeSpan ToTake = TimeSpan.FromMilliseconds(400);

    internal static void Hold(AppWindows windows, AutomationElement screen)
    {
        var handle = AppWindows.Handle(screen);
        if (handle == IntPtr.Zero)
        {
            throw new ProbeException("The window to bring forward has gone.");
        }

        if (Native.IsIconic(handle))
        {
            Native.ShowWindow(handle, Native.SwRestore);
        }

        // Topmost without activating, so an open list is not dismissed by this.
        Native.SetWindowPos(
            handle,
            Native.HwndTopmost,
            0,
            0,
            0,
            0,
            Native.SwpNoMove | Native.SwpNoSize | Native.SwpShowWindow | Native.SwpNoActivate);

        if (IsInFront(windows, screen, handle)
            || TryTake(windows, screen, handle, () => Native.SetForegroundWindow(handle))
            || TryTake(windows, screen, handle, () => SetForegroundAttached(Native.GetForegroundWindow(), handle))
            || TryTake(windows, screen, handle, () => TrySetFocus(screen)))
        {
            return;
        }

        throw new ProbeException(
            $"Windows would not bring \"{ElementWords.Name(screen)}\" to the front: "
            + $"{Describe(Native.GetForegroundWindow())} has it. Anything the probe did now would be "
            + "done to that window's screen, so it stopped.");
    }

    private static bool TryTake(AppWindows windows, AutomationElement screen, IntPtr handle, Func<bool> attempt)
    {
        _ = attempt();

        return Poll.Until(ToTake, () => IsInFront(windows, screen, handle) ? string.Empty : null) is not null;
    }

    private static bool IsInFront(AppWindows windows, AutomationElement screen, IntPtr handle)
    {
        var front = Native.GetForegroundWindow();

        return front == handle || windows.PopupsOf(screen).Contains(front);
    }

    // Attaching to the input of the thread that has the foreground is how a process borrows the right.
    private static bool SetForegroundAttached(IntPtr holder, IntPtr handle)
    {
        var holding = Native.GetWindowThreadProcessId(holder, out _);
        var here = Native.GetCurrentThreadId();
        if (holding == 0 || holding == here)
        {
            return Native.SetForegroundWindow(handle);
        }

        Native.AttachThreadInput(here, holding, true);
        try
        {
            Native.BringWindowToTop(handle);

            return Native.SetForegroundWindow(handle);
        }
        finally
        {
            Native.AttachThreadInput(here, holding, false);
        }
    }

    private static bool TrySetFocus(AutomationElement screen)
    {
        try
        {
            screen.SetFocus();

            return true;
        }
        catch (Exception cannot) when (cannot is InvalidOperationException or ElementNotAvailableException)
        {
            return false;
        }
    }

    private static string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return "nothing";
        }

        var element = Reading.Of(() => AutomationElement.FromHandle(window));
        var name = element is null ? string.Empty : ElementWords.Name(element);

        return name.Length > 0 ? $"\"{name}\"" : $"a window (0x{window:X8})";
    }
}
