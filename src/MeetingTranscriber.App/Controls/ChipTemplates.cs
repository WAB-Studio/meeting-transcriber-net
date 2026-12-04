using MeetingTranscriber.App.ViewModels;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

public sealed partial class ChipTemplates : DataTemplateSelector
{
    public DataTemplate? Label { get; set; }

    public DataTemplate? Add { get; set; }

    // An ItemsControl asks with the container, and the base answers that with nothing.
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => item is AddChip ? Add : Label;
}
