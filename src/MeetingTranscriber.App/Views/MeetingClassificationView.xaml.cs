using CommunityToolkit.Mvvm.Messaging;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace MeetingTranscriber.App.Views;

public sealed partial class MeetingClassificationView : Page
{
    public MeetingClassificationView()
    {
        ViewModel = App.GetService<MeetingClassificationViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        App.GetService<IMessenger>().Register<MeetingClassificationView, LanguageChosen>(this, (view, _) => view.ReadIn());
    }

    public MeetingClassificationViewModel ViewModel { get; }

    public static Style ChipStyle(bool chosen, bool byHand) =>
        Resource(chosen ? "ChipChosen" : byHand ? "ChipFilledByHand" : "Chip");

    public static Style BadgeStyle(bool on) => Resource(on ? "BadgeOn" : "Badge");

    private void ReadIn()
    {
        Bindings.Update();
        ViewModel.Refresh();
    }

    private static Style Resource(string key) => (Style)Application.Current.Resources[key];

    private void OnCorrectKeptName(object sender, RoutedEventArgs e)
    {
        ViewModel.CorrectKeptName();
        KeptNameBox.Focus(FocusState.Programmatic);
        KeptNameBox.SelectAll();
    }

    private void OnKeptNameKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.KeptNameEntered();
        }
        else if (e.Key is VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.KeptNameLeft();
        }
    }

    private void OnKeptNameLeft(object sender, RoutedEventArgs e) => ViewModel.KeptNameLeft();

    private void OnNameFieldLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: PathLevel { Field: { Opened: false } field } } box)
        {
            field.Opened = true;
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        }
    }

    private void OnNameFieldKey(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PathLevel { Field: { } field } })
        {
            return;
        }

        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
            field.SaveCommand.Execute(null);
        }
        else if (e.Key is VirtualKey.Escape)
        {
            e.Handled = true;
            field.CancelCommand.Execute(null);
        }
    }
}
