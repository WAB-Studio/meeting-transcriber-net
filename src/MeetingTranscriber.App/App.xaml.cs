using CommunityToolkit.Mvvm.Messaging;

using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Recording;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;

using Windows.System.UserProfile;

namespace MeetingTranscriber.App;

public partial class App : Application
{
    private readonly IHost _host;

    private MainWindow? _main;
    private PackagingChecksWindow? _checks;
    private CancellationTokenSource? _work;
    private Task? _pump;

    public App()
    {
        InitializeComponent();
        _host = CreateHost();

        var messenger = _host.Services.GetRequiredService<IMessenger>();
        messenger.Register<App, LanguageChosen>(this, (app, chosen) => app.OnLanguageChosen(null, chosen.Language));
        messenger.Register<App, CorpusChosen>(this, (app, _) => app.OnCorpusChosen());
        messenger.Register<App, MeetingsMoved>(this, (app, moved) => app.OnMeetingsMoved(moved));

        UnhandledException += (_, thrown) => Crashes.Write("Application.UnhandledException", thrown.Exception, TimeProvider.System.GetUtcNow());
        AppDomain.CurrentDomain.UnhandledException += (_, thrown) =>
        {
            if (thrown.ExceptionObject is Exception exception)
            {
                Crashes.Write("AppDomain.UnhandledException", exception, TimeProvider.System.GetUtcNow());
            }
        };
        TaskScheduler.UnobservedTaskException += (_, thrown) => Crashes.Write("TaskScheduler.UnobservedTaskException", thrown.Exception, TimeProvider.System.GetUtcNow());
    }

    public static IServiceProvider Services => ((App)Current)._host.Services;

    public static T GetService<T>() where T : notnull => Services.GetRequiredService<T>();

    public static CrashRecord Crashes => GetService<CrashRecord>();

    public static ApplicationHome Home => GetService<ApplicationHome>();

    private static AppSession Session => GetService<AppSession>();

    private static IHost CreateHost()
    {
        var builder = Host.CreateApplicationBuilder();
        var services = builder.Services;

        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AppSession>();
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
        services.AddTransient<ViewModels.SettingsViewModel>();
        services.AddTransient<ViewModels.MeetingListViewModel>();
        services.AddTransient<ViewModels.MeetingDetailViewModel>();
        services.AddTransient<ViewModels.PlayerViewModel>();
        services.AddTransient<ViewModels.MeetingClassificationViewModel>();
        services.AddTransient<ViewModels.AddPersonDialogViewModel>();
        services.AddTransient<ViewModels.NodeDetailViewModel>();
        services.AddTransient<ViewModels.CorrectionsViewModel>();
        services.AddTransient<ViewModels.SpeakerNamesViewModel>();
        services.AddTransient<ViewModels.RecorderViewModel>();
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
        Home.ReportIfAsked();
        Session.Language = UiLanguages.Resolve(GetService<LanguageChoice>().Read(), WindowsLanguages());
        var corpus = Session.Corpus = Home.Corpus.Resolve();

        var said = BringUp(corpus);

        OpenMainWindow(corpus);

        if (said is not null)
        {
            _main?.Report(UiTexts.ThatDidNotGoThrough, said);
        }

        StartWhatThisLaunchOwesTheCorpus(corpus);
    }

    private static readonly string TheMark =
        Path.Combine(AppContext.BaseDirectory, "Assets", "MeetingTranscriber.ico");

    private static string? BringUp(CorpusFolder corpus)
    {
        if (corpus.Folder is not { } folder)
        {
            return null;
        }

        try
        {
            CorpusDatabase.BringUpToThisBuild(folder);
            return null;
        }
        catch (Exception stopped) when (ScreenFailures.Reportable(stopped))
        {
            return stopped.Message;
        }
    }

    private void OpenMainWindow(CorpusFolder corpus)
    {
        var window = ActivatorUtilities.CreateInstance<MainWindow>(Services, Session.Language, corpus);

        ThemeHelper.Apply(window, ChosenTheme());
        window.AppWindow.SetIcon(TheMark);
        window.PackagingChecksAsked += OnPackagingChecksAsked;
        window.StopTheRunner = StopTheRunner;

        window.Closed += (sender, _) =>
        {
            if (ReferenceEquals(sender, _main))
            {
                _main = null;
            }
        };

        _main = window;
        _main.Activate();
    }

    private void OnCorpusChosen()
    {
        var corpus = Session.Corpus = Home.Corpus.Resolve();

        var closing = _main;

        var said = BringUp(corpus);

        OpenMainWindow(corpus);

        if (said is not null)
        {
            _main?.Report(UiTexts.ThatDidNotGoThrough, said);
        }

        closing?.Close();

        StartWhatThisLaunchOwesTheCorpus(corpus);
    }

    private async Task<Action> StopTheRunner()
    {
        var corpus = Session.Corpus;
        _work?.Cancel();

        if (_pump is { } pump)
        {
            await pump;
        }

        return () =>
        {
            if (corpus is not null)
            {
                StartWhatThisLaunchOwesTheCorpus(corpus);
            }
        };
    }

    private async void OnMeetingsMoved(MeetingsMoved moved)
    {
        OnCorpusChosen();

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
            _main?.Report(UiTexts.TheOldCopyWasNotRemoved);
        }
    }

    private void StartWhatThisLaunchOwesTheCorpus(CorpusFolder corpus)
    {
        if (corpus.Folder is { } folder)
        {
            _work?.Cancel();
            var work = new CancellationTokenSource();
            _work = work;

            _pump = Task.Run(async () =>
            {
                WhatALaunchOwes.RunIn(folder);

                await JobRunner.PumpAsync(
                    folder,
                    TimeProvider.System,
                    GetService<DeepgramTranscriptionService>().Sending(),
                    JobRunner.HowOftenTheQueueIsLookedAt,
                    work.Token,
                    GetService<ClaudeCodeService>().Provider()).ConfigureAwait(false);
            });
        }
    }

    private static AppTheme ChosenTheme() => GetService<ThemeChoice>().Read();

    private static IReadOnlyList<string> WindowsLanguages() => GlobalizationPreferences.Languages;

    private void OnPackagingChecksAsked(object? sender, EventArgs e)
    {
        if (_checks is not null)
        {
            _checks.Activate();
            return;
        }

        var window = ActivatorUtilities.CreateInstance<PackagingChecksWindow>(Services, Session.Language);
        ThemeHelper.Apply(window, ChosenTheme());
        window.AppWindow.SetIcon(TheMark);
        window.LanguageChosen += OnLanguageChosen;
        window.Closed += (_, _) => _checks = null;

        _checks = window;
        _checks.Activate();
    }

    private void OnLanguageChosen(object? sender, UiLanguage language)
    {
        Session.Language = language;

        _main?.ReadIn(language);
        _checks?.ReadIn(language);

        try
        {
            GetService<LanguageChoice>().Write(language);
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            _main?.Report(UiTexts.LanguageNotRemembered);
            _checks?.Report(UiTexts.LanguageNotRemembered);
        }
    }
}
