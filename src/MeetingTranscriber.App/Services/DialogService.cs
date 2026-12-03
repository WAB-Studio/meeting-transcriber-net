
using MeetingTranscriber.Domain.Meetings.People;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Services;

public sealed class DialogService : IDialogService
{
    public bool IsShowing { get; private set; }

    public Task<bool> ConfirmAsync(string title, string says, string confirm, string cancel) => ShowAsync(async root =>
    {
        var dialog = new ContentDialog
        {
            Style = (Style)Application.Current.Resources["Notice"],
            Title = title,
            Content = new TextBlock
            {
                Text = says,
                Style = (Style)Application.Current.Resources["BodyText"],
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = confirm,
            CloseButtonText = cancel,
            XamlRoot = root.XamlRoot,

            // A dialog is hosted apart from the themed content, so it is told the theme it opens over.
            RequestedTheme = root.ActualTheme,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    });

    public Task<Guid?> AskWhoAsync(PersonLookupContext openedOver, Person? correcting) =>
        ShowAsync(root => new AddPersonDialog().AskAsync(root, openedOver, correcting));

    public Task ChooseLabelsAsync(LabelPickerViewModel picker) => ShowAsync(root => new LabelPickerDialog(picker).ShowOverAsync(root));

    public Task<LabelPlace?> ChooseWhereAsync(Guid label) => ShowAsync(root => new LabelMoveDialog().ChooseAsync(root, label));

    private async Task<T> ShowAsync<T>(Func<FrameworkElement, Task<T>> show)
    {
        IsShowing = true;

        try
        {
            return await show((FrameworkElement)App.MainWindow.Content);
        }
        finally
        {
            IsShowing = false;
        }
    }
}
