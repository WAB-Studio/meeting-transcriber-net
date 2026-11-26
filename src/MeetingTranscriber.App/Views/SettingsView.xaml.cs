using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class SettingsView : Page
{
    public SettingsView()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        App.GetService<IMessenger>().Register<SettingsView, LanguageChosen>(this, (view, _) => view.ReadIn());
    }

    public SettingsViewModel ViewModel { get; }

    public string In(UiText text) => Ui.Say(text);

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
