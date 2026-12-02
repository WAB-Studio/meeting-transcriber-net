using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class GeneralSettingsViewModel(
    AppSession session,
    ISettingsService settings,
    IThemeService themes,
    ILanguageService languages,
    INotificationService notifications,
    CommandGuard guard) : PreferencesViewModel(session, settings, notifications)
{
    private static readonly AppTheme[] Themes = Enum.GetValues<AppTheme>();
    private static readonly PostRecordingAction[] Afters = [PostRecordingAction.TranscribeAndSummarise, PostRecordingAction.Transcribe, PostRecordingAction.DoNothing];

    public bool HasFolder => Folder is not null;

    [ObservableProperty]
    public partial int AfterIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? LanguageOptions { get; private set; }

    [ObservableProperty]
    public partial int LanguageIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? ThemeOptions { get; private set; }

    [ObservableProperty]
    public partial int ThemeIndex { get; set; } = -1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepMeCommand))]
    public partial string Me { get; set; } = string.Empty;

    protected override void Render()
    {
        LanguageOptions = languages.Options;
        LanguageIndex = languages.CurrentIndex;
        ThemeOptions = [.. Themes.Select(Named)];
        ThemeIndex = Array.IndexOf(Themes, themes.Theme);
        AfterIndex = Saved is null ? -1 : Array.IndexOf(Afters, Saved.PostRecordingAction);
        Me = Saved?.Me ?? string.Empty;
        OnPropertyChanged(nameof(HasFolder));
        KeepMeCommand.NotifyCanExecuteChanged();
    }

    partial void OnAfterIndexChanged(int value)
    {
        if (value >= 0 && Saved is { } saved && Afters[value] != saved.PostRecordingAction)
        {
            var chosen = Afters[value];
            _ = SaveAsync(saved with { PostRecordingAction = chosen }, (corpus, at) => corpus.WhenARecordingEnds(chosen, at));
        }
    }

    partial void OnLanguageIndexChanged(int value) => languages.Choose(value);

    partial void OnThemeIndexChanged(int value)
    {
        if (value < 0 || Themes[value] == themes.Theme)
        {
            return;
        }

        try
        {
            themes.Choose(Themes[value]);
        }
        catch (Exception unwritable) when (ScreenFailures.Reportable(unwritable))
        {
            Notifications.Error("Settings_TheThemeWasNotRemembered".GetLocalized());
        }
    }

    [RelayCommand(CanExecute = nameof(CanKeepMe))]
    private Task KeepMeAsync() => guard.RunAsync(async () =>
    {
        var name = Me.Trim();

        try
        {
            await Settings.KeepMeAsync(Folder!, name);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Notifications.Error("Settings_WhoIsUsingThisWasNotKept".GetLocalized());
            return;
        }

        Saved = (Saved ?? CorpusPreferences.Default) with { Me = name };
        Me = name;
        Notifications.Success("Settings_WhoIsUsingThisIsKept".GetLocalized(name));
    });

    private bool CanKeepMe() => HasFolder && Me.Trim().Length > 0;

    private static string Named(AppTheme theme) => theme switch
    {
        AppTheme.Light => "Settings_ThemeLight".GetLocalized(),
        AppTheme.Dark => "Settings_ThemeDark".GetLocalized(),
        _ => "Settings_ThemeSystem".GetLocalized(),
    };
}
