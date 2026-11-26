using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;

using Windows.System.UserProfile;

namespace MeetingTranscriber.App;

public partial class App : Application
{
    private readonly IHost _host;

    public App()
    {
        InitializeComponent();
        _host = CreateHost();

        UnhandledException += (_, thrown) => Crashes.Write("Application.UnhandledException", thrown.Exception, TimeProvider.System.GetUtcNow());
        AppDomain.CurrentDomain.UnhandledException += (_, thrown) => Crashes.Write("AppDomain.UnhandledException", (Exception)thrown.ExceptionObject, TimeProvider.System.GetUtcNow());
        TaskScheduler.UnobservedTaskException += (_, thrown) => Crashes.Write("TaskScheduler.UnobservedTaskException", thrown.Exception, TimeProvider.System.GetUtcNow());

        var messenger = GetService<IMessenger>();
        messenger.Register<App, LanguageChosen>(this, (_, chosen) => RememberTheLanguage(chosen.Language));
        messenger.Register<App, CorpusChosen>(this, (app, _) => app.OpenTheCorpus());
        messenger.Register<App, MeetingsMoved>(this, (app, moved) => app.OnMeetingsMoved(moved));
    }

    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "MeetingTranscriber.ico");

    public static MainWindow MainWindow { get; private set; } = null!;

    public static T GetService<T>() where T : notnull => ((App)Current)._host.Services.GetRequiredService<T>();

    public static CrashRecord Crashes => GetService<CrashRecord>();

    private static AppSession Session => GetService<AppSession>();

    private static IHost CreateHost()
    {
        var builder = Host.CreateApplicationBuilder();
        var services = builder.Services;

        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AppSession>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<JobRunnerService>();
        services.AddSingleton<PersonDirectory>();
        services.AddSingleton<NodeReading>();
        services.AddSingleton<CorrectingWords>();
        services.AddSingleton<NamingTheVoices>();
        services.AddSingleton<MeetingClassificationService>();
        services.AddSingleton<MeetingListService>();
        services.AddSingleton<MeetingDetailService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<ClaudeCodeService>();
        services.AddSingleton<DeepgramTranscriptionService>();
        services.AddSingleton<PickerService>();
        services.AddTransient<RecordingService>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<MeetingListViewModel>();
        services.AddTransient<MeetingDetailViewModel>();
        services.AddTransient<PlayerViewModel>();
        services.AddTransient<MeetingClassificationViewModel>();
        services.AddTransient<AddPersonDialogViewModel>();
        services.AddTransient<NodeDetailViewModel>();
        services.AddTransient<CorrectionsViewModel>();
        services.AddTransient<SpeakerNamesViewModel>();
        services.AddTransient<RecorderViewModel>();
        services.AddSingleton(_ => ApplicationHome.FromLaunch(LaunchLine()));
        services.AddSingleton(_ => CrashRecord.OfThisUser());
        services.AddSingleton(_ => LanguageChoice.OfThisUser());
        services.AddSingleton(_ => ThemeChoice.OfThisUser());
        services.AddSingleton(_ => SourcesChosenLastTime.OfThisUser());
        services.AddSingleton(_ => DeepgramKey.OfThisInstall());

        return builder.Build();
    }

    private static string? LaunchLine() =>
        Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs().Data
            is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch
            ? launch.Arguments
            : null;

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        GetService<ApplicationHome>().ReportIfAsked();
        Session.Language = UiLanguages.Resolve(GetService<LanguageChoice>().Read(), GlobalizationPreferences.Languages);
        OpenTheCorpus();
    }

    private void OpenTheCorpus()
    {
        var corpus = Session.Corpus = GetService<ApplicationHome>().Corpus.Resolve();
        string? refused = null;

        if (corpus.Folder is { } folder)
        {
            try
            {
                CorpusDatabase.BringUpToThisBuild(folder);
            }
            catch (Exception stopped) when (ScreenFailures.Reportable(stopped))
            {
                refused = stopped.Message;
            }
        }

        var closing = MainWindow;
        MainWindow = new MainWindow();
        MainWindow.Activate();
        closing?.Close();

        if (refused is not null)
        {
            Report(UiTexts.ThatDidNotGoThrough, refused);
        }

        GetService<JobRunnerService>().Start();
    }

    private async void OnMeetingsMoved(MeetingsMoved moved)
    {
        OpenTheCorpus();

        if (!moved.RemoveTheOld)
        {
            return;
        }

        try
        {
            await CorpusMove.RemoveTheOldCopyAsync(moved.From, moved.To);
        }
        catch (Exception stuck) when (ScreenFailures.Reportable(stuck))
        {
            Report(UiTexts.TheOldCopyWasNotRemoved);
        }
    }

    private static void RememberTheLanguage(UiLanguage language)
    {
        try
        {
            GetService<LanguageChoice>().Write(language);
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            Report(UiTexts.LanguageNotRemembered);
        }
    }

    private static void Report(UiText text, params object?[] values) =>
        GetService<IMessenger>().Send(new ReportRequest(TextLine.Says(text, values)));
}
