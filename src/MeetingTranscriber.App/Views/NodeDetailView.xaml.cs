using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MeetingTranscriber.App.Views;

public sealed partial class NodeDetailView : UserControl
{
    public NodeDetailView()
    {
        ViewModel = App.GetService<NodeDetailViewModel>();
        InitializeComponent();
    }

    public NodeDetailViewModel ViewModel { get; }

    public event EventHandler? Left;

    public event EventHandler<Guid>? MeetingChosen;

    public string In(UiText text) => App.GetService<AppSession>().Text(text);

    public static Brush BulletFill(LeftKind kind) => (Brush)Application.Current.Resources[kind switch
    {
        LeftKind.Decision => "OliveBrush",
        LeftKind.Question => "PeakBrush",
        _ => "LineBrush",
    }];

    public void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }

    public void GoBack() => Left?.Invoke(this, EventArgs.Empty);

    private void OnStepClick(object sender, RoutedEventArgs e) => ViewModel.Show((Guid)((FrameworkElement)sender).Tag);

    private void OnMeetingClick(object sender, RoutedEventArgs e) => MeetingChosen?.Invoke(this, (Guid)((FrameworkElement)sender).Tag);
}
