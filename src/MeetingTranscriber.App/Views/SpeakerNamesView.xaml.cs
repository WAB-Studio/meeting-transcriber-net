using CommunityToolkit.Mvvm.Messaging;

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

        App.GetService<IMessenger>().Register<SpeakerNamesView, WhoIsThisRequest>(this, (view, asked) =>
            asked.Reply(view.AskingWhoTheyAre.AskAsync(view.XamlRoot, asked.OpenedOver, asked.Organizations, asked.Correcting)));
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
