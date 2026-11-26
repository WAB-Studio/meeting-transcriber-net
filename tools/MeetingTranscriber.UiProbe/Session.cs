using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// Both artifacts of one screen, unwritten: the host decides where they go.
internal sealed record Screen(string Tree, byte[] Picture, string Size);

// The refusals a start can give before the probe's home is made: which checkout and package this
// is, and whether this copy of the tool is current.
internal sealed record Preflight(Repository Repository, ProbeBuild Probe)
{
    internal static Preflight Check()
    {
        var repository = Repository.Find();

        var probe = ProbeBuild.Current(repository);
        probe.EnsureCurrent();

        return new Preflight(repository, probe);
    }
}

// One running application and every verb on it, shared by both hosts. Disposing it closes what it
// started.
internal sealed class Session : IDisposable
{
    // A hedge, not a synchronisation: Wait is the only thing that synchronises.
    private static readonly TimeSpan AfterAction = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan ForAList = TimeSpan.FromSeconds(5);

    private const int MostListed = 24;

    // A ceiling against a provider whose list never ends.
    private const int MostItems = 2000;

    private static readonly TimeSpan ForAScreen = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan ForHomeReport = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan HoverHold = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan HoverSample = TimeSpan.FromMilliseconds(50);

    // Lets the window under the pointer set its cursor before the first read.
    private static readonly TimeSpan HoverSettle = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan DragStepPause = TimeSpan.FromMilliseconds(20);

    private const int DragSteps = 12;

    private readonly LaunchedApp _app;

    private readonly Freshness _freshness;

    private readonly ProbeBuild _probe;

    private Session(LaunchedApp app, Freshness freshness, ProbeBuild probe)
    {
        _app = app;
        _freshness = freshness;
        _probe = probe;
    }

    internal string Description =>
        $"{_app.AppUserModelId} is process {_app.ProcessId}, from {_app.RunningFrom}"
        + (_app.LeashWarning is null ? string.Empty : Environment.NewLine + _app.LeashWarning);

    internal bool HasGone => _app.HasGone;

    // A window of the wrong build or checkout reads exactly like a window, so both are refused
    // before anything is done to it. So is a launch that never reported the home it was given,
    // since it would be driving the owner's own corpus.
    internal static Session Open(Preflight preflight, ProbeCorpus home)
    {
        var repository = preflight.Repository;

        home.ClearReport();
        var app = LaunchedApp.Start(repository.AppUserModelId, home.LaunchArguments);

        try
        {
            repository.EnsureRunsFromCheckout(app.RunningFrom);

            var freshness = Freshness.Of(repository, app.RunningFrom);
            freshness.EnsureCurrent();

            app.WaitForWindow();

            _ = Poll.Until(ForHomeReport, () => home.IsReported() ? home : null)
                ?? throw new ProbeException(
                    $"The application did not report running in {home.Folder}, so it was started "
                    + "without being told its home and would be driving the owner's own corpus. It "
                    + "was closed and nothing was done to it.");

            Foreground.Hold(app.Windows, app.Windows.Active());

            return new Session(app, freshness, preflight.Probe);
        }
        catch
        {
            app.Dispose();
            throw;
        }
    }

    // Before every server turn: this tool first (a stale copy is stale about everything else),
    // then whether the application is there, then whether its window is old.
    internal void EnsureUsable()
    {
        _probe.EnsureCurrent();

        if (_app.HasGone)
        {
            throw new ProbeException(
                "The application is not running any more — it was closed, or it crashed"
                + $"{_app.ExitDescription}. Start it again.");
        }

        _freshness.EnsureCurrent();
    }

    // Every verb starts here, so all of them agree on which window and that it is in front.
    private IReadOnlyList<AutomationElement> FrontScope()
    {
        var window = _app.Windows.Active();
        Foreground.Hold(_app.Windows, window);

        return _app.Windows.Scope(window);
    }

    // The tree first: the two halves fail independently, and a window can print only its frame
    // while its tree reads whole. The pair is evidence of the tree's moment, the picture at or after.
    internal Screen See()
    {
        var scope = FrontScope();
        var tree = UiTree.Render(scope);

        try
        {
            var picture = WindowPicture.Capture(scope[0], [.. scope.Skip(1).Select(AppWindows.Handle)]);

            return new Screen(tree, picture.Png, picture.Size);
        }
        catch (ProbeException noPicture)
        {
            throw new ScreenshotException(tree, noPicture.Message);
        }
    }

    internal string Tree() => UiTree.Render(FrontScope());

    internal void Kill() => _app.Kill();

    // Invoke and nothing else; a control offering something else says what, so the right verb gets added.
    internal void Press(string target)
    {
        var element = Search.One(FrontScope(), target);

        if (Reading.Flag(() => element.Current.IsEnabled) == false)
        {
            throw new ProbeException($"{ElementWords.Line(element)} is disabled: it cannot be pressed.");
        }

        if (!Search.Supports(element, InvokePattern.Pattern))
        {
            throw new ProbeException(
                $"{ElementWords.Line(element)} is not something that can be pressed. What it offers instead: {Offers(element)}.");
        }

        ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(AfterAction);
    }

    // Sets the value, so no key goes down: a field that commits on Enter needs Key after it.
    internal void Type(string target, string text)
    {
        var element = Search.One(FrontScope(), target);

        if (Reading.Flag(() => element.Current.IsEnabled) == false)
        {
            throw new ProbeException($"{ElementWords.Line(element)} is disabled: nothing can be typed into it.");
        }

        if (!Search.Supports(element, ValuePattern.Pattern))
        {
            throw new ProbeException(
                $"{ElementWords.Line(element)} does not take a value. What it offers instead: {Offers(element)}.");
        }

        var field = (ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern);
        if (Reading.Flag(() => field.Current.IsReadOnly) != false)
        {
            throw new ProbeException($"{ElementWords.Line(element)} is read only.");
        }

        field.SetValue(text);
        Thread.Sleep(AfterAction);
    }

    // Focus, then SendInput: XAML reads keys off the input queue, so a posted WM_KEYDOWN reaches no
    // handler. Focus is read back because SetFocus is best effort, and SendInput only says how many
    // events were queued, not where they went.
    internal void Key(string target, string key)
    {
        var code = Instruction.KeyCode(key);

        var element = Search.One(FrontScope(), target, forKey: true);

        if (Reading.Flag(() => element.Current.IsEnabled) == false)
        {
            throw new ProbeException($"{ElementWords.Line(element)} is disabled: no key reaches it.");
        }

        try
        {
            element.SetFocus();
        }
        catch (Exception cannot) when (cannot is InvalidOperationException or ElementNotAvailableException)
        {
            throw new ProbeException(
                $"{ElementWords.Line(element)} would not take focus, so a key sent now would go to "
                + $"whatever has it instead: {cannot.Message}");
        }

        if (Reading.Flag(() => element.Current.HasKeyboardFocus) != true)
        {
            throw new ProbeException(
                $"{ElementWords.Line(element)} does not have the keyboard, so the \"{key}\" key "
                + "would go wherever the keyboard is. Bring the application in front and try again; "
                + "a control that never takes focus wants press or type instead.");
        }

        // Down and up in one call: SendInput interleaves nothing within one call.
        Native.Input[] both =
        [
            new()
            {
                Type = Native.InputKeyboard,
                Union = new Native.InputUnion { Keyboard = new Native.KeyboardInput { wVk = code } },
            },
            new()
            {
                Type = Native.InputKeyboard,
                Union = new Native.InputUnion { Keyboard = new Native.KeyboardInput { wVk = code, dwFlags = Native.KeyUp } },
            },
        ];

        if (Native.SendInput((uint)both.Length, both, Native.InputSize) != both.Length)
        {
            throw new ProbeException(
                $"Windows would not take the \"{key}\" key for {ElementWords.Line(element)}, and "
                + $"said {Marshal.GetLastWin32Error()}. Something has the input queue: a UAC "
                + "prompt, a locked workstation, or an application running higher than this one.");
        }

        Thread.Sleep(AfterAction);
    }

    // A closed combo box has no items in the tree, so it is expanded, the item waited for and
    // selected (the element the wait found, before a light-dismiss popup can close), then collapsed.
    internal void Choose(string container, string item)
    {
        var list = Search.One(FrontScope(), container);

        var opens = Search.Supports(list, ExpandCollapsePattern.Pattern)
            ? (ExpandCollapsePattern)list.GetCurrentPattern(ExpandCollapsePattern.Pattern)
            : null;
        opens?.Expand();

        var chosen = Poll.Until(ForAList, () => Search.Filter(ListItems(list), item) is [var only] ? only : null);

        if (chosen is null)
        {
            // Read while the list is still open: a closed one lists nothing.
            var all = ListItems(list);
            var offered = string.Join(Environment.NewLine + "  ", all.Take(MostListed).Select(ElementWords.Line));
            var rest = all.Count > MostListed ? $"{Environment.NewLine}  ... and {all.Count - MostListed} more" : string.Empty;

            opens?.Collapse();

            throw new ProbeException(
                $"\"{item}\" is not one thing in {ElementWords.Line(list)}. What is in it:"
                + Environment.NewLine + "  " + offered + rest);
        }

        // An item a virtualised list never drew supports nothing else until realised.
        if (Search.Supports(chosen, VirtualizedItemPattern.Pattern))
        {
            ((VirtualizedItemPattern)chosen.GetCurrentPattern(VirtualizedItemPattern.Pattern)).Realize();
        }

        IgnoreIfDisabledByIt(list, () => ((SelectionItemPattern)chosen.GetCurrentPattern(SelectionItemPattern.Pattern)).Select());

        if (opens is not null && Reading.Flag(() => opens.Current.ExpandCollapseState == ExpandCollapseState.Expanded) == true)
        {
            IgnoreIfDisabledByIt(list, opens.Collapse);
        }

        Thread.Sleep(AfterAction);
    }

    // A pick that moves something disables the list while it does, and UI Automation then throws
    // from the call that worked (measured on channel 0's picker mid-recording). Still enabled means
    // the refusal is real.
    private static void IgnoreIfDisabledByIt(AutomationElement list, Action act)
    {
        try
        {
            act();
        }
        catch (ElementNotEnabledException) when (Reading.Flag(() => list.Current.IsEnabled) == false)
        {
        }
    }

    // Through ItemContainerPattern where offered, because a virtualised list's undrawn items are
    // not in the tree and the answer would depend on the scroll position.
    private static List<AutomationElement> ListItems(AutomationElement list)
    {
        if (!Search.Supports(list, ItemContainerPattern.Pattern))
        {
            return Search.All(list, SelectionItemPattern.Pattern);
        }

        var container = (ItemContainerPattern)list.GetCurrentPattern(ItemContainerPattern.Pattern);
        var items = new List<AutomationElement>();

        for (AutomationElement? found = null; items.Count < MostItems;)
        {
            var previous = found;
            found = Reading.Of(() => container.FindItemByProperty(previous, null, null));
            if (found is null)
            {
                break;
            }

            items.Add(found);
        }

        return items;
    }

    // Across every window, since what is awaited is usually on one that did not exist at the press;
    // that window becomes the screen. On more than one it refuses rather than pick by z-order.
    internal string Wait(string target)
    {
        string? trouble = null;

        var arrived = Poll.Until(ForAScreen, () =>
        {
            var on = new List<AutomationElement>();
            foreach (var window in _app.Windows.All())
            {
                try
                {
                    if (Search.Matching(_app.Windows.Scope(window), target).Count > 0)
                    {
                        on.Add(window);
                    }
                }
                catch (ProbeException unreadable)
                {
                    // A window in flux may settle; the budget reports it if not.
                    trouble = unreadable.Message;
                }
            }

            return on.Count > 0 ? on : null;
        });

        if (arrived is null)
        {
            var windows = _app.Windows.All();
            throw new ProbeException(
                $"\"{target}\" never appeared within {ForAScreen.TotalSeconds:0} seconds. "
                + $"Windows open: {(windows.Count > 0 ? AppWindows.Names(windows) : "none")}."
                + (trouble is null ? string.Empty : Environment.NewLine + trouble));
        }

        if (arrived.Count > 1)
        {
            throw new ProbeException(
                $"\"{target}\" is on {arrived.Count} of the application's windows — "
                + $"{AppWindows.Names(arrived)} — so it does not say which screen this is. "
                + "Wait for something only the screen you mean has on it.");
        }

        _app.Windows.SetScreen(arrived[0]);
        Foreground.Hold(_app.Windows, arrived[0]);

        return ElementWords.Name(arrived[0]);
    }

    // A sequence, not the last read: `hand from 0.0 s; arrow at 0.85 s` is a flicker.
    internal string Hover(string target)
    {
        var element = Search.One(FrontScope(), target);
        var (x, y) = Centre(element);

        Pointer.MoveTo(x, y);
        Thread.Sleep(HoverSettle);

        var seen = new List<(string Cursor, TimeSpan At)>();
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < HoverHold)
        {
            var now = Pointer.Cursor().Name;
            if (seen.Count == 0 || seen[^1].Cursor != now)
            {
                seen.Add((now, clock.Elapsed));
            }

            Thread.Sleep(HoverSample);
        }

        return $"hovered {ElementWords.Line(element)}: " + string.Join(
            "; ",
            seen.Select((one, at) => at == 0
                ? $"{one.Cursor} from 0.0 s"
                : $"{one.Cursor} at {one.At.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)} s"));
    }

    internal string Drag(string target, int dx, int dy)
    {
        var scope = FrontScope();
        var element = Search.One(scope, target);
        var (x, y) = Centre(element);

        var windowBefore = RectOf(scope[0]);
        var valueBefore = RangeOf(element);

        DragPointer(x, y, x + dx, y + dy);

        var said = $"dragged {ElementWords.Line(element)} by {dx},{dy}: window {windowBefore} then {RectOf(scope[0])}";
        var valueAfter = RangeOf(element);

        return valueBefore is null && valueAfter is null
            ? said
            : $"{said}; value {valueBefore ?? "none"} then {valueAfter ?? "none"}";
    }

    // With the mouse and not TextPattern.Select, which does not raise what a real selection raises
    // (the Corregir pill listens to that). Read back, because a drag that selected the wrong words
    // would otherwise say done.
    internal string Select(string target, string text)
    {
        var element = Search.One(FrontScope(), target);

        if (!Search.Supports(element, TextPattern.Pattern))
        {
            throw new ProbeException(
                $"{ElementWords.Line(element)} offers no text to select. What it offers instead: {Offers(element)}.");
        }

        var pattern = (TextPattern)element.GetCurrentPattern(TextPattern.Pattern);
        var found = pattern.DocumentRange.FindText(text, backward: false, ignoreCase: false)
            ?? throw new ProbeException($"{ElementWords.Line(element)} has no \"{text}\" in it.");

        var lines = found.GetBoundingRectangles();
        if (lines.Length == 0)
        {
            throw new ProbeException(
                $"\"{text}\" is in {ElementWords.Line(element)} but not on the screen: it has no "
                + "rectangle to press and drag across.");
        }

        var first = lines[0];
        var last = lines[^1];
        DragPointer(
            (int)first.Left + 1,
            (int)(first.Top + (first.Height / 2)),
            (int)last.Right - 1,
            (int)(last.Top + (last.Height / 2)));

        var selected = string.Concat(pattern.GetSelection().Select(range => range.GetText(-1)));

        return selected == text
            ? $"selected \"{selected}\" in {ElementWords.Line(element)}"
            : throw new ProbeException($"Dragging across \"{text}\" in {ElementWords.Line(element)} selected \"{selected}\" instead.");
    }

    // The answer is the rectangle the window took, which a minimum content size may override.
    internal string Size(int width, int height)
    {
        var window = FrontScope()[0];

        if (!Native.SetWindowPos(
            AppWindows.Handle(window), IntPtr.Zero, 0, 0, width, height, Native.SwpNoMove | Native.SwpNoZOrder | Native.SwpNoActivate))
        {
            throw new ProbeException($"Windows would not size \"{ElementWords.Name(window)}\" ({Marshal.GetLastWin32Error()}).");
        }

        Thread.Sleep(AfterAction);

        return $"the window is now {RectOf(window)}";
    }

    public void Dispose() => _app.Dispose();

    // In steps so the application sees a drag, not a jump; released in finally, since a button
    // left down poisons the desktop.
    private static void DragPointer(int fromX, int fromY, int toX, int toY)
    {
        Pointer.MoveTo(fromX, fromY);
        Thread.Sleep(DragStepPause);
        Pointer.Press();
        try
        {
            for (var step = 1; step <= DragSteps; step++)
            {
                Pointer.MoveTo(fromX + ((toX - fromX) * step / DragSteps), fromY + ((toY - fromY) * step / DragSteps));
                Thread.Sleep(DragStepPause);
            }
        }
        finally
        {
            Pointer.Release();
        }

        Thread.Sleep(AfterAction);
    }

    private static (int X, int Y) Centre(AutomationElement element)
    {
        var box = Reading.Flag(() => element.Current.IsOffscreen) == true
            ? System.Windows.Rect.Empty
            : Reading.Of(() => (object)element.Current.BoundingRectangle) is System.Windows.Rect read
                ? read
                : System.Windows.Rect.Empty;

        return box.IsEmpty || box.Width <= 0 || box.Height <= 0
            ? throw new ProbeException(
                $"{ElementWords.Line(element)} has no place on the screen to put the pointer: it is offscreen or has no size.")
            : ((int)(box.Left + (box.Width / 2)), (int)(box.Top + (box.Height / 2)));
    }

    private static string RectOf(AutomationElement window) =>
        Native.GetWindowRect(AppWindows.Handle(window), out var rect)
            ? $"{rect.Width}x{rect.Height} at {rect.Left},{rect.Top}"
            : "gone";

    private static string? RangeOf(AutomationElement element) =>
        Search.Supports(element, RangeValuePattern.Pattern)
            ? Reading.Of(() => ((RangeValuePattern)element.GetCurrentPattern(RangeValuePattern.Pattern))
                .Current.Value.ToString(CultureInfo.InvariantCulture))
            : null;

    private static string Offers(AutomationElement element)
    {
        var patterns = Reading.Of(() => element.GetSupportedPatterns()) ?? [];

        return patterns.Length > 0
            ? string.Join(", ", patterns.Select(one => one.ProgrammaticName.Replace("PatternIdentifiers.Pattern", string.Empty)))
            : "nothing";
    }
}
