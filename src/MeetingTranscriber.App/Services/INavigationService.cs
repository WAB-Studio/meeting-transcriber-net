using Microsoft.UI.Xaml.Controls;

namespace MeetingTranscriber.App.Services;

public interface INavigationService
{
    event EventHandler<Type>? Navigated;

    Frame? Frame { get; set; }

    bool CanGoBack { get; }

    void NavigateTo<TViewModel>(object? parameter = null);

    void GoBack();
}
