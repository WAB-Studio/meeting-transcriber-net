using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace MeetingTranscriber.App.Views;

public sealed partial class LabelPickerDialog : ContentDialog
{
    public LabelPickerDialog(LabelPickerViewModel picker)
    {
        ViewModel = picker;
        InitializeComponent();
    }

    public LabelPickerViewModel ViewModel { get; }

    public Task<ContentDialogResult> ShowOverAsync(FrameworkElement over)
    {
        XamlRoot = over.XamlRoot;
        RequestedTheme = over.ActualTheme;
        return ShowAsync().AsTask();
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => Search.Focus(FocusState.Programmatic);

    private void OnTypedKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
            ViewModel.ChooseFirst();
        }
    }
}
