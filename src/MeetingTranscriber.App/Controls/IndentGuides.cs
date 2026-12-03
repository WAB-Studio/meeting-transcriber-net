using MeetingTranscriber.App.Helpers;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

// One thin line for each level a label tree row is below the top, in the panel's BorderBrush, drawn
// again when the theme changes that brush. Stretched to the row's height, the lines of one row meet
// those of the next.
public sealed partial class IndentGuides : StackPanel
{
    public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(
        nameof(Depth), typeof(int), typeof(IndentGuides), new PropertyMetadata(0, (guides, _) => ((IndentGuides)guides).Draw()));

    public IndentGuides()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Left;
        IsHitTestVisible = false;
        RegisterPropertyChangedCallback(BorderBrushProperty, (_, _) => Draw());
    }

    public int Depth
    {
        get => (int)GetValue(DepthProperty);
        set => SetValue(DepthProperty, value);
    }

    private void Draw()
    {
        Children.Clear();
        for (var level = 0; level < Depth; level++)
        {
            Children.Add(new Border { Width = Ui.Step, BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = BorderBrush });
        }
    }
}
