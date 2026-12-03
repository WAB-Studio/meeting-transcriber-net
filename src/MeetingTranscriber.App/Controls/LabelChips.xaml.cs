using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

public sealed partial class LabelChips : UserControl
{
    public static readonly DependencyProperty PickerProperty = DependencyProperty.Register(
        nameof(Picker), typeof(LabelPickerViewModel), typeof(LabelChips), new PropertyMetadata(null));

    public LabelChips() => InitializeComponent();

    public LabelPickerViewModel? Picker
    {
        get => (LabelPickerViewModel?)GetValue(PickerProperty);
        set => SetValue(PickerProperty, value);
    }
}
