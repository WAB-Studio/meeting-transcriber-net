using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class LabelView : Page
{
    public LabelView()
    {
        ViewModel = App.GetService<LabelViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    public LabelViewModel ViewModel { get; }
}
