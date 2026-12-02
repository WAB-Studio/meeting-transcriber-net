namespace MeetingTranscriber.App.ViewModels;

public interface INavigationAware
{
    void OnNavigatedTo(object? parameter);

    void OnNavigatedFrom(bool goingBack)
    {
    }

    bool CanNavigateFrom() => true;
}
