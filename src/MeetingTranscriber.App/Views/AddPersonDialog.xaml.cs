using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace MeetingTranscriber.App.Views;

public sealed partial class AddPersonDialog : ContentDialog
{
    public AddPersonDialog()
    {
        ViewModel = App.GetService<AddPersonDialogViewModel>();
        InitializeComponent();
    }

    public AddPersonDialogViewModel ViewModel { get; }

    public string In(UiText text) => App.GetService<AppSession>().Text(text);

    public async Task<Guid?> AskAsync(XamlRoot over, OpenedOver openedOver, IReadOnlyList<Node> organizations, Person? correcting)
    {
        ViewModel.Prepare(openedOver, organizations, correcting);
        Bindings.Update();
        XamlRoot ??= over;

        if (over.Content is FrameworkElement root)
        {
            RequestedTheme = root.ActualTheme;
        }

        await ShowAsync();
        return ViewModel.Made;
    }

    private void OnSaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args) => args.Cancel = !ViewModel.Save();

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;

            if (ViewModel.Save())
            {
                Hide();
            }
        }
    }

    private void OnSuggestionClick(object sender, RoutedEventArgs e)
    {
        ViewModel.Made = (Guid)((FrameworkElement)sender).Tag;
        Hide();
    }
}
