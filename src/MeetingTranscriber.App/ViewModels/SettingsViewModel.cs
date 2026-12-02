using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MeetingTranscriber.App.ViewModels;

public enum SettingsSection
{
    General,
    Deepgram,
    Summaries,
    Nodex,
    Storage,
    People,
}

// Settings is the home of what the app is set up with and what it keeps: one section per entry of its
// index. The first step, before anybody is named, shows only what a recording needs.
public sealed partial class SettingsViewModel(
    GeneralSettingsViewModel general,
    DeepgramSettingsViewModel deepgram,
    SummarySettingsViewModel summaries,
    NodexSettingsViewModel nodex,
    StorageSettingsViewModel storage,
    PeopleViewModel people,
    INavigationService navigation) : ObservableObject, INavigationAware
{
    public GeneralSettingsViewModel General { get; } = general;

    public DeepgramSettingsViewModel Deepgram { get; } = deepgram;

    public SummarySettingsViewModel Summaries { get; } = summaries;

    public NodexSettingsViewModel Nodex { get; } = nodex;

    public StorageSettingsViewModel Storage { get; } = storage;

    public PeopleViewModel People { get; } = people;

    public bool IsWhole => !IsFirstStep;

    public bool ShowsGeneral => IsFirstStep || Section is SettingsSection.General;

    public bool ShowsDeepgram => IsFirstStep || Section is SettingsSection.Deepgram;

    public bool ShowsSummaries => IsWhole && Section is SettingsSection.Summaries;

    public bool ShowsNodex => IsWhole && Section is SettingsSection.Nodex;

    public bool ShowsStorage => IsWhole && Section is SettingsSection.Storage;

    public bool ShowsPeople => IsWhole && Section is SettingsSection.People;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWhole), nameof(ShowsGeneral), nameof(ShowsDeepgram), nameof(ShowsSummaries), nameof(ShowsNodex), nameof(ShowsStorage), nameof(ShowsPeople))]
    public partial bool IsFirstStep { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsGeneral), nameof(ShowsDeepgram), nameof(ShowsSummaries), nameof(ShowsNodex), nameof(ShowsStorage), nameof(ShowsPeople))]
    public partial SettingsSection Section { get; set; }

    public void OnNavigatedTo(object? parameter)
    {
        IsFirstStep = parameter is true;
        General.Open();
        Deepgram.Open();
        Summaries.Open();
        Nodex.Open();
        Storage.Open();
        People.Refresh();
    }

    public bool CanNavigateFrom() => !Storage.IsMoving;

    public void OnNavigatedFrom(bool goingBack)
    {
        IsFirstStep = false;
        Summaries.Close();
        Storage.CancelMove();
        Deepgram.Close();
        Nodex.Close();
    }

    [RelayCommand]
    private void GoBack() => navigation.GoBack();
}
