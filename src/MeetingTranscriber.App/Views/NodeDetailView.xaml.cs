using MeetingTranscriber.Domain.Knowledge;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MeetingTranscriber.App.Views;

public sealed partial class NodeDetailView : Page
{
    public NodeDetailView()
    {
        ViewModel = App.GetService<NodeDetailViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    public NodeDetailViewModel ViewModel { get; }

    public static Brush BulletFill(LeftKind kind) => (Brush)Application.Current.Resources[kind switch
    {
        LeftKind.Decision => "OliveBrush",
        LeftKind.Question => "PeakBrush",
        _ => "LineBrush",
    }];
}
