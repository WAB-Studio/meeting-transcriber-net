using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Views;

public sealed partial class LabelMoveDialog : ContentDialog
{
    public LabelMoveDialog()
    {
        ViewModel = App.GetService<LabelMoveViewModel>();
        InitializeComponent();
    }

    public LabelMoveViewModel ViewModel { get; }

    public async Task<LabelPlace?> ChooseAsync(FrameworkElement over, Guid label)
    {
        ViewModel.Prepare(label);
        Bindings.Update();
        XamlRoot = over.XamlRoot;
        RequestedTheme = over.ActualTheme;
        return await ShowAsync() == ContentDialogResult.Primary ? ViewModel.Chosen : null;
    }
}
