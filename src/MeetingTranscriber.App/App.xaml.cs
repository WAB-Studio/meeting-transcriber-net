using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;
using MeetingTranscriber.Recording.Recorder;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace MeetingTranscriber.App;

public partial class App : Application
{
#if DEBUG
    private const string HomeName = CorpusLocation.DevelopmentFolderName;
#else
    private const string HomeName = CorpusLocation.ApplicationFolderName;
#endif

    private readonly IHost _host;

    public App()
    {
        InitializeComponent();
        _host = CreateHost();

        // The last resort, for what got past every CommandGuard: written, then left unhandled so the
        // process ends rather than go on over state a defect left half changed. A recording's spool
        // outlives that and is offered again at the next start.
        UnhandledException += (_, thrown) => Crashes.Write("Application.UnhandledException", thrown.Exception, TimeProvider.System.GetUtcNow());
        AppDomain.CurrentDomain.UnhandledException += (_, thrown) => Crashes.Write("AppDomain.UnhandledException", (Exception)thrown.ExceptionObject, TimeProvider.System.GetUtcNow());
        TaskScheduler.UnobservedTaskException += (_, thrown) => Crashes.Write("TaskScheduler.UnobservedTaskException", thrown.Exception, TimeProvider.System.GetUtcNow());

        var messenger = GetService<IMessenger>();
        messenger.Register<App, LanguageChosen>(this, (_, _) => OnLanguageChosen());
        messenger.Register<App, CorpusChanged>(this, (app, changed) => _ = OnCorpusChangedAsync(changed));
    }

    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "MeetingTranscriber.ico");

    public static MainWindow MainWindow { get; private set; } = null!;

    public static T GetService<T>() where T : notnull => ((App)Current)._host.Services.GetRequiredService<T>();

    public static CrashRecord Crashes => GetService<CrashRecord>();

    private static IHost CreateHost()
    {
        var builder = Host.CreateApplicationBuilder();
        var services = builder.Services;

        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AppSession>();
        services.AddSingleton(_ => ApplicationHome.FromLaunch(LaunchLine(), HomeName));
        services.AddSingleton(_ => CrashRecord.OfThisUser());
        services.AddSingleton<CommandGuard>();
        services.AddSingleton(_ => ThemeChoice.OfThisUser());
        services.AddSingleton(_ => SourceChoiceStore.OfThisUser());
        services.AddSingleton<IDeepgramKey>(_ => DeepgramKey.OfThisInstall());
        services.AddSingleton<DeepgramTranscriptionService>();
        services.AddSingleton<IPersonDirectory, PersonDirectory>();
        services.AddSingleton<ILabelService, LabelService>();
        services.AddSingleton<ICorrectionService, CorrectionService>();
        services.AddSingleton<ISpeakerNamingService, SpeakerNamingService>();

        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<ILanguageService, LanguageService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IPickerService, PickerService>();
        services.AddSingleton<JobRunnerWorker>();
        services.AddSingleton<IJobRunnerService>(provider => provider.GetRequiredService<JobRunnerWorker>());
        services.AddHostedService(provider => provider.GetRequiredService<JobRunnerWorker>());
        services.AddSingleton<IClaudeCodeService, ClaudeCodeService>();
        services.AddSingleton(new NodexAccess(HomeName));
        services.AddSingleton<INodexService, NodexService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IMeetingListService, MeetingListService>();
        services.AddSingleton<IMeetingDetailService, MeetingDetailService>();
        services.AddTransient<IRecordingService, RecordingService>();

        services.AddTransient<ShellViewModel>();
        services.AddTransient<RecorderViewModel>();
        services.AddTransient<MeetingListViewModel>();
        services.AddTransient<MeetingDetailViewModel>();
        services.AddTransient<PlayerViewModel>();
        services.AddTransient<LabelViewModel>();
        services.AddTransient<LabelPickerViewModel>();
        services.AddTransient<Func<LabelPickerViewModel>>(provider => provider.GetRequiredService<LabelPickerViewModel>);
        services.AddTransient<LabelMoveViewModel>();
        services.AddTransient<LabelsViewModel>();
        services.AddTransient<MeetingTypesViewModel>();
        services.AddTransient<AddPersonDialogViewModel>();
        services.AddTransient<SpeakerNamesViewModel>();
        services.AddTransient<CorrectionsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<GeneralSettingsViewModel>();
        services.AddTransient<DeepgramSettingsViewModel>();
        services.AddTransient<SummarySettingsViewModel>();
        services.AddTransient<NodexSettingsViewModel>();
        services.AddTransient<StorageSettingsViewModel>();
        services.AddTransient<PeopleViewModel>();

        return builder.Build();
    }

    private static string? LaunchLine() =>
        AppInstance.GetCurrent().GetActivatedEventArgs().Data
            is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch
            ? launch.Arguments
            : null;

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        var home = GetService<ApplicationHome>();

        // One window per home: launching again brings the open one forward instead of opening a second.
        var instance = AppInstance.FindOrRegisterForKey(home.Folder.FullName);
        if (!instance.IsCurrent)
        {
            await instance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Exit();
            return;
        }

        // No window yet while an update is being looked for: that launch opens one anyway.
        instance.Activated += (_, _) => MainWindow?.DispatcherQueue.TryEnqueue(BringForward);

        if (await PackageUpdate.InstallingAsync())
        {
            return;
        }

        home.ReportIfAsked();
        LanguageService.Apply();
        OpenTheCorpus();
        _host.Start();
    }

    // Opens whichever corpus the setting names, in a new window, and starts the job runner over it.
    private static void OpenTheCorpus()
    {
        var corpus = GetService<AppSession>().Corpus = GetService<ApplicationHome>().Corpus.Resolve();
        string? refused = null;

        if (corpus.Folder is { } folder)
        {
            try
            {
                CorpusDatabase.Migrate(folder);
            }
            catch (Exception stopped) when (ScreenFailures.Reportable(stopped))
            {
                refused = stopped.Message;
            }
        }

        OpenTheWindow();

        if (refused is not null)
        {
            GetService<INotificationService>().Error("Common_ThatDidNotGoThrough".GetLocalized(refused));
        }

        GetService<IJobRunnerService>().Restart();
    }

    // After a move the new copy is already the one in use; the old one goes only if asked.
    private static async Task OnCorpusChangedAsync(CorpusChanged changed)
    {
        OpenTheCorpus();

        if (changed.OldCopyToRemove is not { } moved)
        {
            return;
        }

        try
        {
            await CorpusMove.RemoveOldCopyAsync(moved.From, moved.To);
        }
        catch (Exception stuck) when (ScreenFailures.Reportable(stuck))
        {
            GetService<INotificationService>().Error("Settings_TheOldCopyWasNotRemoved".GetLocalized());
        }
    }

    private static void OpenTheWindow()
    {
        var closing = MainWindow;
        MainWindow = new MainWindow();
        MainWindow.Closed += OnWindowClosed;
        MainWindow.Activate();
        closing?.Close();
    }

    private static void BringForward()
    {
        if (MainWindow.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        MainWindow.Activate();
    }

    // The window in use closing is the application ending, so the job runner lets go of its lease first.
    private static void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (ReferenceEquals(sender, MainWindow))
        {
            ((App)Current)._host.StopAsync().GetAwaiter().GetResult();
        }
    }

    // Text read through x:Uid is resolved once, when a page is built, so a new language takes a new
    // window. Not while recording: the recorder lives in the window and closing it would end the meeting.
    private static void OnLanguageChosen()
    {
        if (!GetService<AppSession>().IsRecording)
        {
            OpenTheWindow();
        }

        GetService<INavigationService>().NavigateTo<SettingsViewModel>();
    }
}
