using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class CorrectionsView : Page
{
    public CorrectionsView()
    {
        ViewModel = App.GetService<CorrectionsViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    public CorrectionsViewModel ViewModel { get; }
}
