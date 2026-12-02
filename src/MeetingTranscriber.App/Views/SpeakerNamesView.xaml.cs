using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class SpeakerNamesView : Page
{
    public SpeakerNamesView()
    {
        ViewModel = App.GetService<SpeakerNamesViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    public SpeakerNamesViewModel ViewModel { get; }

    public static Thickness Edge(bool unnamed) => new(unnamed ? 1.5 : 0);

    private void OnScrolled(object sender, ScrollViewerViewChangedEventArgs e) => CorrectionPill.Dismiss();
}
