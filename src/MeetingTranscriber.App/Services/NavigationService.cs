using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MeetingTranscriber.App.Services;

public sealed class NavigationService : INavigationService
{
    private static readonly Dictionary<Type, Type> Pages = new()
    {
        [typeof(MeetingListViewModel)] = typeof(MeetingListView),
        [typeof(MeetingDetailViewModel)] = typeof(MeetingDetailView),
        [typeof(NodeDetailViewModel)] = typeof(NodeDetailView),
        [typeof(MeetingClassificationViewModel)] = typeof(MeetingClassificationView),
        [typeof(SpeakerNamesViewModel)] = typeof(SpeakerNamesView),
        [typeof(CorrectionsViewModel)] = typeof(CorrectionsView),
        [typeof(SettingsViewModel)] = typeof(SettingsView),
    };

    private Frame? _frame;
    private INavigationAware? _current;

    public event EventHandler<Type>? Navigated;

    public Frame? Frame
    {
        get => _frame;
        set
        {
            if (_frame is not null)
            {
                _frame.Navigating -= OnNavigating;
                _frame.Navigated -= OnNavigated;
            }

            _current?.OnNavigatedFrom(goingBack: true);
            _current = null;
            _frame = value;

            if (_frame is not null)
            {
                _frame.Navigating += OnNavigating;
                _frame.Navigated += OnNavigated;
            }
        }
    }

    public bool CanGoBack => _frame?.CanGoBack ?? false;

    public void NavigateTo<TViewModel>(object? parameter = null) => _frame?.Navigate(Pages[typeof(TViewModel)], parameter);

    public void GoBack()
    {
        if (CanGoBack)
        {
            _frame!.GoBack();
        }
    }

    private void OnNavigating(object sender, NavigatingCancelEventArgs e) =>
        e.Cancel = _current is not null && !_current.CanNavigateFrom();

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        _current?.OnNavigatedFrom(e.NavigationMode == NavigationMode.Back);
        _current = (e.Content as FrameworkElement)?.DataContext as INavigationAware;
        _current?.OnNavigatedTo(e.Parameter);

        if (_current is not null)
        {
            Navigated?.Invoke(this, _current.GetType());
        }
    }
}
