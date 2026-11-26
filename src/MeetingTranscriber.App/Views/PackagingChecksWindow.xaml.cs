using System.Collections;
using System.Diagnostics;
using System.Globalization;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using Windows.ApplicationModel;
using Windows.Storage.Pickers;

namespace MeetingTranscriber.App.Views;

public sealed partial class PackagingChecksWindow : Window
{
    private const string ProbeFileName = "meeting-transcriber-probe.txt";
    private const string ReportFileName = "packaging-checks.txt";

    private readonly LanguageService _languages = App.GetService<LanguageService>();
    private readonly List<string> _report = [];
    private string? _status;

    public PackagingChecksWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(App.IconPath);
        ThemeHelper.Apply(this, App.GetService<ThemeChoice>().Read());

        Say("PackagingChecks_Package".GetLocalized(), Package.Current.Id.FamilyName);
        Say("PackagingChecks_InstalledAt".GetLocalized(), Package.Current.InstalledLocation.Path);
        Say("PackagingChecks_Process".GetLocalized(), Environment.ProcessPath ?? string.Empty);

        Title = "Recorder_PackagingChecks".GetLocalized();
        LanguagePicker.ItemsSource = _languages.Options;
        LanguagePicker.SelectedIndex = _languages.CurrentIndex;
    }

    private async void OnRunEnvironmentProbe(object sender, RoutedEventArgs e)
    {
        EnvironmentButton.IsEnabled = false;
        try
        {
            Blank();
            Say("PackagingChecks_ChildEnvironmentHeading".GetLocalized());

            var child = await CaptureChildEnvironmentAsync();
            var parent = Environment.GetEnvironmentVariables()
                .Cast<DictionaryEntry>()
                .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty,
                              StringComparer.OrdinalIgnoreCase);

            Say("PackagingChecks_VariablesInTheApp".GetLocalized(), parent.Count);
            Say("PackagingChecks_VariablesInTheChild".GetLocalized(), child.Count);

            var onlyInChild = child.Keys.Except(parent.Keys, StringComparer.OrdinalIgnoreCase).Order().ToArray();
            var onlyInParent = parent.Keys.Except(child.Keys, StringComparer.OrdinalIgnoreCase).Order().ToArray();

            Blank();
            Say("PackagingChecks_OnlyInTheChild".GetLocalized(), onlyInChild.Length);
            foreach (var key in onlyInChild)
            {
                Dump($"  {key}={child[key]}");
            }

            Blank();
            Say("PackagingChecks_OnlyInTheApp".GetLocalized(), onlyInParent.Length);
            foreach (var key in onlyInParent)
            {
                Dump($"  {key}={parent[key]}");
            }

            Blank();
            Say("PackagingChecks_TheChildEnvironmentInFull".GetLocalized());
            foreach (var (key, value) in child.OrderBy(pair => pair.Key))
            {
                Dump($"  {key}={value}");
            }

            await ReportChildRedirectionAsync();

            Blank();
            Say("PackagingChecks_CompareTheEnvironmentByHand".GetLocalized());

            Status("PackagingChecks_ChildEnvironmentCheckDone".GetLocalized());
        }
        catch (Exception ex)
        {
            Say("Common_Failed".GetLocalized());
            Dump(ex.ToString());
            Status("PackagingChecks_ChildEnvironmentCheckFailed".GetLocalized());
        }
        finally
        {
            EnvironmentButton.IsEnabled = true;
        }
    }

    private async void OnRunFileSystemProbe(object sender, RoutedEventArgs e)
    {
        FileSystemButton.IsEnabled = false;
        try
        {
            Blank();
            Say("PackagingChecks_WritePathHeading".GetLocalized());

            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                Say("PackagingChecks_NoFolderWasChosen".GetLocalized());
                Status("PackagingChecks_WritePathCheckCancelled".GetLocalized());
                return;
            }

            var chosen = Path.Combine(folder.Path, ProbeFileName);
            var stamp = Guid.NewGuid().ToString();
            await File.WriteAllTextAsync(chosen, stamp);

            var readBack = File.Exists(chosen) ? await File.ReadAllTextAsync(chosen) : null;

            Say("PackagingChecks_ChosenPath".GetLocalized(), chosen);
            Say("PackagingChecks_ExistsThere".GetLocalized(), Word(File.Exists(chosen)));
            Say("PackagingChecks_ContentsReadBack".GetLocalized(), readBack ?? "-");
            Say("PackagingChecks_ContentsMatch".GetLocalized(), Word(readBack == stamp));

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appDataProbe = Path.Combine(localAppData, ProbeFileName);
            await File.WriteAllTextAsync(appDataProbe, stamp);

            Blank();
            Say("PackagingChecks_LocalAppDataResolvedTo".GetLocalized(), localAppData);
            Say("PackagingChecks_WrittenAt".GetLocalized(), appDataProbe);

            var packageRoot = Path.Combine(
                Path.GetDirectoryName(localAppData.TrimEnd(Path.DirectorySeparatorChar))!,
                "Local", "Packages", Package.Current.Id.FamilyName);
            Say("PackagingChecks_PackageRoot".GetLocalized(), packageRoot);
            Say("PackagingChecks_PackageRootExists".GetLocalized(), Word(Directory.Exists(packageRoot)));

            foreach (var shadow in FindShadows(packageRoot))
            {
                Say("PackagingChecks_RedirectedCopy".GetLocalized(), shadow);
            }

            Blank();
            Say("PackagingChecks_CheckTheWritePathByHand".GetLocalized(), folder.Path, ProbeFileName);

            Status("PackagingChecks_WritePathCheckDone".GetLocalized());
        }
        catch (Exception ex)
        {
            Say("Common_Failed".GetLocalized());
            Dump(ex.ToString());
            Status("PackagingChecks_WritePathCheckFailed".GetLocalized());
        }
        finally
        {
            FileSystemButton.IsEnabled = true;
        }
    }

    private async void OnSaveReport(object sender, RoutedEventArgs e)
    {
        try
        {
            var target = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                ReportFileName);
            await File.WriteAllTextAsync(target, ReportText());
            Status("PackagingChecks_ReportSavedAt".GetLocalized(), target);
        }
        catch (Exception ex)
        {
            Status("PackagingChecks_ReportNotSaved".GetLocalized(), ex.Message);
        }
    }

    private void OnLanguageChosen(object sender, SelectionChangedEventArgs e) => _languages.Choose(LanguagePicker.SelectedIndex);

    private async Task ReportChildRedirectionAsync()
    {
        const string ChildProbeFileName = "meeting-transcriber-child-probe.txt";

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var stamp = Guid.NewGuid().ToString();

        var startInfo = new ProcessStartInfo("cmd.exe", $"/c echo {stamp}> \"%LOCALAPPDATA%\\{ChildProbeFileName}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using (var child = Process.Start(startInfo) ?? throw new InvalidOperationException("cmd.exe did not start."))
        {
            await child.WaitForExitAsync();
        }

        var containerPath = Path.Combine(
            Path.GetDirectoryName(localAppData.TrimEnd(Path.DirectorySeparatorChar))!,
            "Local", "Packages", Package.Current.Id.FamilyName, "LocalCache", "Local", ChildProbeFileName);

        Blank();
        Say("PackagingChecks_ChildWriteToLocalAppData".GetLocalized());
        Say("PackagingChecks_StampWritten".GetLocalized(), stamp);
        Say("PackagingChecks_InTheContainer".GetLocalized(), Word(File.Exists(containerPath)), containerPath);

        if (File.Exists(containerPath))
        {
            Say("PackagingChecks_ChildInheritsTheRedirection".GetLocalized());
        }
        else
        {
            Say("PackagingChecks_ChildWritesOutsideTheContainer".GetLocalized(), Path.Combine(localAppData, ChildProbeFileName));
        }
    }

    private static async Task<Dictionary<string, string>> CaptureChildEnvironmentAsync()
    {
        var startInfo = new ProcessStartInfo("cmd.exe", "/c set")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var child = Process.Start(startInfo)
            ?? throw new InvalidOperationException("cmd.exe did not start.");

        var output = await child.StandardOutput.ReadToEndAsync();
        await child.WaitForExitAsync();

        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> FindShadows(string packageRoot) =>
        Directory.Exists(packageRoot) ? Directory.EnumerateFiles(packageRoot, ProbeFileName, SearchOption.AllDirectories) : [];

    private static string Word(bool value) => value ? "Common_Yes".GetLocalized() : "Common_No".GetLocalized();

    private void Say(string text, params object?[] values)
    {
        _report.Add(string.Format(CultureInfo.CurrentCulture, text, values));
        Render();
    }

    private void Dump(string line)
    {
        _report.Add(line);
        Render();
    }

    private void Blank() => Dump(string.Empty);

    private void Status(string text, params object?[] values)
    {
        _status = string.Format(CultureInfo.CurrentCulture, text, values);
        Render();
    }

    private string ReportText() =>
        string.Join(Environment.NewLine, _report);

    private void Render()
    {
        OutputText.Text = ReportText();
        StatusText.Text = _status ?? string.Empty;
    }
}
