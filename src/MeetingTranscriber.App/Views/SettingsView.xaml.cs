using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    public string In(UiText text) => Ui.Say(text);

    public void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }
}
