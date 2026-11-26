using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Presentation;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly AppSession _session;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly SettingsService _settings;
    private readonly IMessenger _messenger;
    private readonly List<TextLine> _report = [];
    private bool _listExpanded;

    public ShellViewModel(AppSession session, INavigationService navigation, IDialogService dialogs, SettingsService settings, IMessenger messenger)
    {
        _session = session;
        _navigation = navigation;
        _dialogs = dialogs;
        _settings = settings;
        _messenger = messenger;

        navigation.Navigated += OnNavigated;
        messenger.Register<ShellViewModel, ReportRequest>(this, (shell, asked) => shell.AddToReport(asked.Line));
        messenger.Register<ShellViewModel, ReportCleared>(this, (shell, _) => shell.ClearTheReport());
        messenger.Register<ShellViewModel, LanguageChosen>(this, (shell, _) => shell.Render());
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    public partial string Report { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    public bool HasReport => Report.Length > 0;

    public void Start()
    {
        _navigation.NavigateTo<MeetingListViewModel>();

        if (_settings.IsMeMissing(_session.Corpus))
        {
            _navigation.NavigateTo<SettingsViewModel>(true);
        }

        Render();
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
    private void OpenSettings() => _navigation.NavigateTo<SettingsViewModel>();

    private void OnNavigated(object? sender, Type current)
    {
        IsOnTheList = current == typeof(MeetingListViewModel);
        CanGoBack = _navigation.CanGoBack;
        PlaceTheRecorder(travel: false);
    }

    private void PlaceTheRecorder(bool travel) =>
        _messenger.Send(new RecorderRoomChanged(IsOnTheList && !_listExpanded, travel));

    private void AddToReport(TextLine line)
    {
        _report.Add(line);
        Render();
    }

    private void ClearTheReport()
    {
        _report.Clear();
        Render();
    }

    private void Render()
    {
        Report = string.Join(Environment.NewLine, _report.Select(line => line.In(_session.Language)));
        Status = _session.Corpus?.Refusal is null ? string.Empty : _session.Text(UiTexts.ChangeWhereTheCorpusIsFromSettings);
    }
}
