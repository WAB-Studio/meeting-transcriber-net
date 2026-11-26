using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Presentation;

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
        App.GetService<IMessenger>().Register<SpeakerNamesView, LanguageChosen>(this, (view, _) => view.ReadIn());
    }

    public SpeakerNamesViewModel ViewModel { get; }

    public string In(UiText text) => Ui.Say(text);

    public static Thickness Edge(bool unnamed) => new(unnamed ? 1.5 : 0);

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
