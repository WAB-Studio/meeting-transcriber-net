using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly AppSession _session;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly ISettingsService _settings;
    private readonly IMessenger _messenger;
    private bool _listExpanded;
    private Type? _on;

    public ShellViewModel(AppSession session, INavigationService navigation, IDialogService dialogs, ISettingsService settings, IMessenger messenger)
    {
        _session = session;
        _navigation = navigation;
        _dialogs = dialogs;
        _settings = settings;
        _messenger = messenger;

        navigation.Navigated += OnNavigated;
        messenger.Register<ShellViewModel, MeetingListExpanded>(this, (shell, expanded) =>
        {
            shell._listExpanded = expanded.IsExpanded;
            shell.PlaceTheRecorder(travel: true);
        });
    }

    [ObservableProperty]
    public partial bool IsOnTheList { get; private set; }

    [ObservableProperty]
    public partial bool CanGoBack { get; private set; }

    public void Start()
    {
        _navigation.NavigateTo<MeetingListViewModel>();

        if (_settings.IsMeMissing(_session.Corpus))
        {
            _navigation.NavigateTo<SettingsViewModel>(true);
        }
    }

    public void Dispose()
    {
        _navigation.Navigated -= OnNavigated;
        _messenger.UnregisterAll(this);
    }

    [RelayCommand]
    private void GoBack()
    {
        if (!_dialogs.IsShowing)
        {
            _navigation.GoBack();
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        if (_on != typeof(SettingsViewModel))
        {
            _navigation.NavigateTo<SettingsViewModel>();
        }
    }

    private void OnNavigated(object? sender, Type current)
    {
        _on = current;
        IsOnTheList = current == typeof(MeetingListViewModel);
        CanGoBack = _navigation.CanGoBack;
        PlaceTheRecorder(travel: false);
    }

    private void PlaceTheRecorder(bool travel) =>
        _messenger.Send(new RecorderRoomChanged(IsOnTheList && !_listExpanded, travel));
}
