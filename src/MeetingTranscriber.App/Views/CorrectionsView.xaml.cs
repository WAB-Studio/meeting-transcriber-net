using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class CorrectionsView : UserControl
{
    public CorrectionsView()
    {
        ViewModel = App.GetService<CorrectionsViewModel>();
        InitializeComponent();
    }

    public CorrectionsViewModel ViewModel { get; }

    public string In(UiText text) => Ui.Say(text);

    public void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
