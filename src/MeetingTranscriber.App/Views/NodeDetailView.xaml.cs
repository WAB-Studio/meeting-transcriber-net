using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Presentation;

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
        App.GetService<IMessenger>().Register<NodeDetailView, LanguageChosen>(this, (view, _) => view.ReadIn());
    }

    public NodeDetailViewModel ViewModel { get; }

    public string In(UiText text) => App.GetService<AppSession>().Text(text);

    public static Brush BulletFill(LeftKind kind) => (Brush)Application.Current.Resources[kind switch
    {
        LeftKind.Decision => "OliveBrush",
        LeftKind.Question => "PeakBrush",
        _ => "LineBrush",
    }];

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
