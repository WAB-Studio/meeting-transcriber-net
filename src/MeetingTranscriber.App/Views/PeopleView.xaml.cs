using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class PeopleView : Page
{
    public PeopleView()
    {
        ViewModel = App.GetService<PeopleViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    public PeopleViewModel ViewModel { get; }
}
