using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class SummarySettingsViewModel(
    AppSession session,
    ISettingsService settings,
    IClaudeCodeService claudeCode,
    IPickerService pickers,
    INotificationService notifications,
    CommandGuard guard) : PreferencesViewModel(session, settings, notifications)
{
    private static readonly SummaryModel[] Models = Enum.GetValues<SummaryModel>();
    private static readonly SummaryEffort[] Efforts = Enum.GetValues<SummaryEffort>();

    private SummaryAvailability? _claudeCode;
    private bool _claudeCodeTested;
    private int _claudeCodeAsk;
    private bool _isOpen;

    [ObservableProperty]
    public partial IReadOnlyList<string>? ModelOptions { get; private set; }

    [ObservableProperty]
    public partial int ModelIndex { get; set; } = -1;

    [ObservableProperty]
    public partial IReadOnlyList<string>? EffortOptions { get; private set; }

    [ObservableProperty]
    public partial int EffortIndex { get; set; } = -1;

    [ObservableProperty]
    public partial bool SuggestsLabels { get; set; }

    [ObservableProperty]
    public partial string? ClaudeCodePath { get; private set; }

    [ObservableProperty]
    public partial string ClaudeCodeStatus { get; private set; } = string.Empty;

    public override void Open()
    {
        _isOpen = true;
        _claudeCode = null;
        _claudeCodeTested = false;
        base.Open();
        _ = CheckClaudeCodeAsync();
    }

    public void Close() => _isOpen = false;

    protected override void Render()
    {
        ModelOptions = [.. Models.Select(Named)];
        ModelIndex = Saved is null ? -1 : Array.IndexOf(Models, Saved.Model);
        EffortOptions = [.. Efforts.Select(Named)];
        EffortIndex = Saved is null ? -1 : Array.IndexOf(Efforts, Saved.Effort);
        SuggestsLabels = Saved?.SuggestsLabels ?? false;
        RenderClaudeCode();
    }

    partial void OnModelIndexChanged(int value)
    {
        if (value >= 0 && Saved is { } saved && Models[value] != saved.Model)
        {
            var chosen = Models[value];
            _ = SaveAsync(saved with { Model = chosen }, (corpus, at) => corpus.SummaryModel(chosen, at));
        }
    }

    partial void OnEffortIndexChanged(int value)
    {
        if (value >= 0 && Saved is { } saved && Efforts[value] != saved.Effort)
        {
            var chosen = Efforts[value];
            _ = SaveAsync(saved with { Effort = chosen }, (corpus, at) => corpus.SummaryEffort(chosen, at));
        }
    }

    partial void OnSuggestsLabelsChanged(bool value)
    {
        if (Saved is { } saved && value != saved.SuggestsLabels)
        {
            _ = SaveAsync(saved with { SuggestsLabels = value }, (corpus, at) => corpus.SuggestsLabels(value, at));
        }
    }

    private void RenderClaudeCode()
    {
        ClaudeCodePath = claudeCode.Executable()?.FullName;
        var said = _claudeCode?.Is switch
        {
            Availability.Answers => _claudeCodeTested ? "Settings_ClaudeCodeAnswers" : null,
            Availability.NotOnThisMachine => "Settings_ClaudeCodeIsNotOnThisMachine",
            Availability.DoesNotAnswer => "Settings_ClaudeCodeDidNotAnswer",
            _ => null,
        };
        ClaudeCodeStatus = said?.GetLocalized(_claudeCode?.Said) ?? string.Empty;
    }

    [RelayCommand]
    private Task TestClaudeCodeAsync() => guard.RunAsync(async () =>
    {
        _claudeCodeTested = true;
        await CheckClaudeCodeAsync();
    });

    [RelayCommand]
    private Task ChangeClaudeCodeAsync() => guard.RunAsync(async () =>
    {
        FileInfo? executable;

        try
        {
            executable = await pickers.PickFileAsync(".exe", ".cmd");
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            Notifications.Error("Settings_TheFilePickerDidNotOpen".GetLocalized());
            return;
        }

        if (executable is null)
        {
            return;
        }

        try
        {
            await Task.Run(() => claudeCode.Choose(executable));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
            return;
        }

        _claudeCode = null;
        _claudeCodeTested = false;
        RenderClaudeCode();
        await CheckClaudeCodeAsync();
    });

    private async Task CheckClaudeCodeAsync()
    {
        var ask = ++_claudeCodeAsk;
        var availability = await Task.Run(() => claudeCode.Provider().IsAvailableAsync(CancellationToken.None));

        if (_isOpen && ask == _claudeCodeAsk)
        {
            _claudeCode = availability;
            RenderClaudeCode();
        }
    }

    private static string Named(SummaryModel model) => model switch
    {
        SummaryModel.Opus => "Settings_SummaryModelOpus".GetLocalized(),
        SummaryModel.Haiku => "Settings_SummaryModelHaiku".GetLocalized(),
        SummaryModel.Fable => "Settings_SummaryModelFable".GetLocalized(),
        _ => "Settings_SummaryModelSonnet".GetLocalized(),
    };

    private static string Named(SummaryEffort effort) => effort switch
    {
        SummaryEffort.Medium => "Settings_EffortMedium".GetLocalized(),
        SummaryEffort.Low => "Settings_EffortLow".GetLocalized(),
        _ => "Settings_EffortHigh".GetLocalized(),
    };
}
