using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// The application's windows, and which one is the screen. The screen is what the script last
// waited on (or the only window), never whatever the desktop has in front: that is decided by the
// last click, and a picture of the wrong window under the right name would be believed.
internal sealed class AppWindows(int processId)
{
    private IntPtr _screen;

    internal void SetScreen(AutomationElement window) => _screen = Handle(window);

    // Top-level `Window`s with no owner: WinUI leaves helper windows at the top level too, and an
    // owned window is a popup of its owner.
    internal IReadOnlyList<AutomationElement> All()
    {
        var mine = new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));

        var found = AutomationElement.RootElement.FindAll(TreeScope.Children, mine);

        var windows = new List<AutomationElement>(found.Count);
        for (var index = 0; index < found.Count; index++)
        {
            if (Native.GetWindow(Handle(found[index]), Native.GwOwner) == IntPtr.Zero)
            {
                windows.Add(found[index]);
            }
        }

        return windows;
    }

    // Visible windows of this process whose owner chain reaches the screen. EnumWindows, because UI
    // Automation reports a platform-opened list as a window only some of the time.
    internal IReadOnlyList<IntPtr> PopupsOf(AutomationElement screen)
    {
        var screenHandle = Handle(screen);
        var popups = new List<IntPtr>();

        Native.EnumWindows(
            (window, _) =>
            {
                if (window != screenHandle && Native.IsWindowVisible(window))
                {
                    Native.GetWindowThreadProcessId(window, out var owner);
                    if (owner == (uint)processId && OwnedBy(window, screenHandle))
                    {
                        popups.Add(window);
                    }
                }

                return true;
            },
            IntPtr.Zero);

        return popups;
    }

    // The screen and then its popups: the elements every verb looks in.
    internal IReadOnlyList<AutomationElement> Scope(AutomationElement screen)
    {
        var scope = new List<AutomationElement> { screen };

        foreach (var popup in PopupsOf(screen))
        {
            if (Reading.Of(() => AutomationElement.FromHandle(popup)) is { } element)
            {
                scope.Add(element);
            }
        }

        return scope;
    }

    private static bool OwnedBy(IntPtr window, IntPtr screen)
    {
        // A ceiling so a looping chain on somebody's desktop cannot hang the probe.
        for (var depth = 0; depth < 16; depth++)
        {
            window = Native.GetWindow(window, Native.GwOwner);
            if (window == IntPtr.Zero)
            {
                return false;
            }

            if (window == screen)
            {
                return true;
            }
        }

        return false;
    }

    internal AutomationElement Active()
    {
        var windows = All();
        if (windows.Count == 0)
        {
            throw new ProbeException($"The application (process {processId}) has no window open.");
        }

        if (windows.FirstOrDefault(window => Handle(window) == _screen) is { } named)
        {
            return named;
        }

        _screen = IntPtr.Zero;

        if (windows.Count == 1)
        {
            return windows[0];
        }

        throw new ProbeException(
            $"The application has {windows.Count} windows open — {Names(windows)} — and the script "
            + "has not said which one it is on. Say so with `wait <something on it>`.");
    }

    // A packaged app runs a while before its first window exists, and the window a while before its content.
    internal void WaitForContent(TimeSpan budget)
    {
        _ = Poll.Until(budget, () => All()
                .FirstOrDefault(window => Reading.Of(() => window.FindFirst(TreeScope.Children, Condition.TrueCondition)) is not null))
            ?? throw new ProbeException(
                $"The application started as process {processId} but no window of it had anything on "
                + $"it within {budget.TotalSeconds:0} seconds.");
    }

    internal static string Names(IEnumerable<AutomationElement> windows) =>
        string.Join(", ", windows.Select(window => $"\"{ElementWords.Name(window)}\""));

    // Zero once the element has gone: closing one window of the application closes the others.
    internal static IntPtr Handle(AutomationElement window)
    {
        try
        {
            return new IntPtr(window.Current.NativeWindowHandle);
        }
        catch (ElementNotAvailableException)
        {
            return IntPtr.Zero;
        }
    }
}
