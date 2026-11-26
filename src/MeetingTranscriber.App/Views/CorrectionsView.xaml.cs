using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class CorrectionsView : Page
{
    public CorrectionsView()
    {
        ViewModel = App.GetService<CorrectionsViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        App.GetService<IMessenger>().Register<CorrectionsView, LanguageChosen>(this, (view, _) => view.ReadIn());
    }

    public CorrectionsViewModel ViewModel { get; }

    public string In(UiText text) => Ui.Say(text);

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
