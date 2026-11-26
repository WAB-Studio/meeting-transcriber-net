using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// Turns a word in an instruction into an element, by one rule for every verb: the x:Name, then the
// exact words on it, then words containing it. The first tier with a match decides, and more than
// one match in it is an error, never a coin toss.
internal static class Search
{
    private const int MostShown = 24;

    internal static IReadOnlyList<AutomationElement> Matching(IReadOnlyList<AutomationElement> scope, string target) =>
        Filter(All(scope), target);

    // `forKey`: a radio row and its label carry the same words and only the row takes the keyboard,
    // so a tie is broken in favour of the focusable ones.
    internal static AutomationElement One(IReadOnlyList<AutomationElement> scope, string target, bool forKey = false)
    {
        var considered = All(scope);
        var matches = Filter(considered, target);

        if (forKey && matches.Count > 1)
        {
            var focusable = matches.Where(element => Reading.Flag(() => element.Current.IsKeyboardFocusable) == true).ToList();
            if (focusable.Count > 0)
            {
                matches = focusable;
            }
        }

        if (matches.Count == 1)
        {
            return matches[0];
        }

        if (matches.Count > 1)
        {
            var all = string.Join(Environment.NewLine + "  ", matches.Select(ElementWords.Line));
            throw new ProbeException(
                $"\"{target}\" names {matches.Count} things on this screen:{Environment.NewLine}  {all}");
        }

        var some = string.Join(Environment.NewLine + "  ", considered.Take(MostShown).Select(ElementWords.Line));
        var rest = considered.Count > MostShown
            ? $"{Environment.NewLine}  ... and {considered.Count - MostShown} more"
            : string.Empty;

        throw new ProbeException(
            $"Nothing on \"{ElementWords.Name(scope[0])}\" answers to \"{target}\". "
            + $"What is there:{Environment.NewLine}  {some}{rest}");
    }

    // Takes a gathered set because a virtualised list's items have to be asked of the list.
    internal static List<AutomationElement> Filter(List<AutomationElement> considered, string target)
    {
        var byId = considered.Where(element => ElementWords.Id(element).Equals(target, StringComparison.Ordinal)).ToList();
        if (byId.Count > 0)
        {
            return byId;
        }

        var byName = considered.Where(element => ElementWords.Name(element).Equals(target, StringComparison.Ordinal)).ToList();
        if (byName.Count > 0)
        {
            return byName;
        }

        return considered.Where(element => ElementWords.Name(element).Contains(target, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    // The screen, then its popups; a popup is best effort, since a tooltip closes on its own.
    internal static List<AutomationElement> All(IReadOnlyList<AutomationElement> scope)
    {
        var considered = All(scope[0]);

        foreach (var popup in scope.Skip(1))
        {
            try
            {
                considered.AddRange(All(popup));
            }
            catch (ProbeException)
            {
            }
        }

        return considered;
    }

    // A walk that did not cover the whole screen is refused: "nothing answers to that" about half a
    // screen is a wrong answer.
    internal static List<AutomationElement> All(AutomationElement root, AutomationPattern? mustSupport = null)
    {
        var considered = new List<AutomationElement>();
        var whole = UiTree.Walk(root, (element, _) =>
        {
            if (mustSupport is null || Supports(element, mustSupport))
            {
                considered.Add(element);
            }
        });

        return whole
            ? considered
            : throw new ProbeException(
                $"\"{ElementWords.Name(root)}\" could not be read whole, so nothing on it can be "
                + $"looked for.{Environment.NewLine}{UiTree.PartialNotice}");
    }

    internal static bool Supports(AutomationElement element, AutomationPattern pattern) =>
        Reading.Flag(() => element.TryGetCurrentPattern(pattern, out _)) == true;
}
