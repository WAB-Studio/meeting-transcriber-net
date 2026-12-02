using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// How an element is spelled in the tree and in every message, so what an agent reads is what it
// can write back.
internal static class ElementWords
{
    internal static string Name(AutomationElement element) => Reading.Of(() => element.Current.Name) ?? string.Empty;

    internal static string Id(AutomationElement element) => Reading.Of(() => element.Current.AutomationId) ?? string.Empty;

    internal static string Line(AutomationElement element)
    {
        var type = (Reading.Of(() => element.Current.ControlType.ProgrammaticName) ?? string.Empty)
            .Replace("ControlType.", string.Empty);
        var id = Id(element);
        var name = Name(element);

        return type
            + (id.Length > 0 ? $" #{id}" : string.Empty)
            + (name.Length > 0 ? $" \"{name}\"" : string.Empty);
    }
}
