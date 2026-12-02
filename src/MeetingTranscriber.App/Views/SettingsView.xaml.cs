using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class SettingsView : Page
{
    public SettingsView()
    {
        ViewModel = App.GetService<SettingsViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        Loaded += (_, _) => Sections.SelectedItem ??= Sections.MenuItems[(int)ViewModel.Section];
    }

    public SettingsViewModel ViewModel { get; }

    private void OnSectionChosen(NavigationView sender, NavigationViewSelectionChangedEventArgs args) =>
        ViewModel.Section = Enum.Parse<SettingsSection>((string)((FrameworkElement)args.SelectedItem).Tag);
}
