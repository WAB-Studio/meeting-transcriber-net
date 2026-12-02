using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Controls;

public sealed partial class ChannelStrip : UserControl
{
    public static readonly DependencyProperty ChannelProperty = DependencyProperty.Register(
        nameof(Channel), typeof(ChannelViewModel), typeof(ChannelStrip), new PropertyMetadata(null));

    public ChannelStrip() => InitializeComponent();

    public ChannelViewModel? Channel
    {
        get => (ChannelViewModel?)GetValue(ChannelProperty);
        set => SetValue(ChannelProperty, value);
    }

    private void OnOpened(object? sender, object e) => Channel?.Opened();
}
