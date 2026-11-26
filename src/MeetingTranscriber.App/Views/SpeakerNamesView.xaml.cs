using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class SpeakerNamesView : UserControl
{
    public SpeakerNamesView()
    {
        ViewModel = App.GetService<SpeakerNamesViewModel>();
        InitializeComponent();
    }

    public SpeakerNamesViewModel ViewModel { get; }

    public string In(UiText text) => Ui.Say(text);

    public static Thickness Edge(bool unnamed) => new(unnamed ? 1.5 : 0);

    public void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
