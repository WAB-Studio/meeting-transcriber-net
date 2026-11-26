using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

internal static class DropDownBuilder
{
    public static DropDown Build(
        Func<UiText, string> say,
        Style style,
        IReadOnlyList<(Guid Id, string Name)> offered,
        Guid? standing,
        Action<Guid?> chose,
        IReadOnlyList<(UiText Words, Action Chose)> alsoOffered,
        UiText placeholder,
        string nameWhenEmpty,
        string automationId,
        Func<bool> drawing)
    {
        var picker = new DropDown
        {
            Style = style,
            PlaceholderText = say(placeholder),
            ItemsSource = (string[])
            [
                say(UiTexts.NoneOfThese),
                .. offered.Select(one => one.Name),
                .. alsoOffered.Select(one => say(one.Words)),
            ],
        };

        var at = offered
            .Select((one, position) => (one.Id, At: position))
            .FirstOrDefault(found => found.Id == standing, (Id: Guid.Empty, At: -1));

        picker.SelectedIndex = at.At < 0 ? -1 : at.At + 1;

        AutomationProperties.SetAutomationId(picker, automationId);

        AutomationProperties.SetName(picker, at.At < 0 ? nameWhenEmpty : offered[at.At].Name);

        picker.SelectionChanged += (_, _) =>
        {
            if (drawing() || picker.SelectedIndex < 0)
            {
                return;
            }

            if (picker.SelectedIndex > offered.Count)
            {
                alsoOffered[picker.SelectedIndex - offered.Count - 1].Chose();
                return;
            }

            chose(picker.SelectedIndex == 0 ? null : offered[picker.SelectedIndex - 1].Id);
        };

        return picker;
    }
}
