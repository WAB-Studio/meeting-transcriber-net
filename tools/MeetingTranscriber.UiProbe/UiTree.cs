using System.Text;
using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// The control-view tree of a screen, as text. Walk is the only thing that decides what is in a
// tree, for both the dump and the search, so nothing can be pressed that the dump never printed.
internal static class UiTree
{
    // Past these a screen is a runaway, and hanging on it would look like the application hanging.
    private const int MostElements = 4000;

    private const int DeepestNesting = 60;

    internal const string PartialNotice =
        "... this tree is not all of the screen: it hit a ceiling, or a branch of it went away "
        + "while it was being read. Nothing may be concluded from what is missing.";

    private static readonly TreeWalker View = TreeWalker.ControlViewWalker;

    // Depth first, root included; false when the walk did not reach everything.
    internal static bool Walk(AutomationElement root, Action<AutomationElement, int> visit)
    {
        var seen = 0;
        return Descend(root, 0, ref seen, visit);
    }

    private static bool Descend(AutomationElement element, int depth, ref int seen, Action<AutomationElement, int> visit)
    {
        if (seen >= MostElements || depth > DeepestNesting)
        {
            return false;
        }

        seen++;
        visit(element, depth);

        // Not through Reading: null means "no more" and a throw means "the rest was never seen".
        AutomationElement? child;
        try
        {
            child = View.GetFirstChild(element);
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }

        var whole = true;
        while (child is not null)
        {
            whole &= Descend(child, depth + 1, ref seen, visit);

            try
            {
                child = View.GetNextSibling(child);
            }
            catch (ElementNotAvailableException)
            {
                return false;
            }
        }

        return whole;
    }

    // scope[0] is the screen and the rest its popups. The cursor line is said only when the cursor
    // is over one of them.
    internal static string Render(IReadOnlyList<AutomationElement> scope)
    {
        var window = scope[0];
        var text = new StringBuilder();
        text.Append("window \"").Append(ElementWords.Name(window)).Append('"')
            .Append(" hwnd=0x").Append(AppWindows.Handle(window).ToString("X8"))
            .Append(" pid=").Append(Reading.Of(() => window.Current.ProcessId.ToString()) ?? "gone")
            .Append(" read ").Append(DateTime.UtcNow.ToString("O"))
            .AppendLine();

        try
        {
            var cursor = Pointer.Cursor();
            if (scope.Any(one => Contains(one, cursor.X, cursor.Y)))
            {
                text.Append("cursor: ").Append(cursor.Name).Append(" at ")
                    .Append(cursor.X).Append(',').Append(cursor.Y).AppendLine();
            }
        }
        catch (ProbeException)
        {
        }

        var whole = Append(window, text);

        foreach (var popup in scope.Skip(1))
        {
            text.Append("popup hwnd=0x").Append(AppWindows.Handle(popup).ToString("X8"))
                .Append(" \"").Append(ElementWords.Name(popup)).Append('"').AppendLine();

            whole &= Append(popup, text);
        }

        if (!whole)
        {
            text.AppendLine(PartialNotice);
        }

        return text.ToString();
    }

    private static bool Append(AutomationElement root, StringBuilder text) =>
        Walk(root, (element, depth) => text.Append(' ', depth * 2).AppendLine(LineFor(element)));

    private static bool Contains(AutomationElement window, int x, int y) =>
        Native.GetWindowRect(AppWindows.Handle(window), out var rect)
        && x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;

    private static string LineFor(AutomationElement element)
    {
        var line = new StringBuilder(ElementWords.Line(element));

        // A field's name is its label; its value is what was typed.
        var value = Search.Supports(element, ValuePattern.Pattern)
            ? Reading.Of(() => ((ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern)).Current.Value)
            : null;

        foreach (var (label, said) in new[]
        {
            ("value", value),
            ("help", Reading.Of(() => element.Current.HelpText)),
            ("status", Reading.Of(() => element.Current.ItemStatus)),
        })
        {
            if (!string.IsNullOrEmpty(said))
            {
                line.Append("  ").Append(label).Append("=\"").Append(said).Append('"');
            }
        }

        if (Reading.Flag(() => element.Current.IsEnabled) == false)
        {
            line.Append("  disabled");
        }

        if (Reading.Flag(() => element.Current.IsOffscreen) == true)
        {
            line.Append("  offscreen");
        }

        return line.ToString();
    }
}
