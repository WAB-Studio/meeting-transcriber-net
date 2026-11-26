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

    public static Brush BulletFill(InsightKind kind) => (Brush)Application.Current.Resources[kind switch
    {
        InsightKind.Decision => "OliveBrush",
        InsightKind.Question => "PeakBrush",
        _ => "LineBrush",
    }];
}
