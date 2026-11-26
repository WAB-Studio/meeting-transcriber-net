using System.Collections;
using System.Diagnostics;

using MeetingTranscriber.Presentation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using Windows.ApplicationModel;
using Windows.Storage.Pickers;

namespace MeetingTranscriber.App.Views;

public sealed partial class PackagingChecksWindow : Window
{
    private static readonly UiLanguage[] Languages = Enum.GetValues<UiLanguage>();

    private const string ProbeFileName = "meeting-transcriber-probe.txt";
    private const string ReportFileName = "packaging-checks.txt";

    private readonly List<TextLine> _report = [];

    private UiLanguage _language;

    private TextLine? _status;

    public PackagingChecksWindow(UiLanguage language)
    {
        _language = language;

        InitializeComponent();

        Say(UiTexts.Package, Package.Current.Id.FamilyName);
        Say(UiTexts.InstalledAt, Package.Current.InstalledLocation.Path);
        Say(UiTexts.Process, Environment.ProcessPath ?? string.Empty);

        ReadIn(language);
    }

    public event EventHandler<UiLanguage>? LanguageChosen;

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();
        Title = UiTexts.PackagingChecks.In(language);
        Render();

        LanguagePicker.ItemsSource = Languages.Select(offered => In(UiLanguages.Endonym(offered))).ToArray();
        LanguagePicker.SelectedIndex = Array.IndexOf(Languages, language);
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private async void OnRunEnvironmentProbe(object sender, RoutedEventArgs e)
    {
        EnvironmentButton.IsEnabled = false;
        try
        {
            Blank();
            Say(UiTexts.ChildEnvironmentHeading);

            var child = await CaptureChildEnvironmentAsync();
            var parent = Environment.GetEnvironmentVariables()
                .Cast<DictionaryEntry>()
                .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty,
                              StringComparer.OrdinalIgnoreCase);

            Say(UiTexts.VariablesInTheApp, parent.Count);
            Say(UiTexts.VariablesInTheChild, child.Count);

            var onlyInChild = child.Keys.Except(parent.Keys, StringComparer.OrdinalIgnoreCase).Order().ToArray();
            var onlyInParent = parent.Keys.Except(child.Keys, StringComparer.OrdinalIgnoreCase).Order().ToArray();

            Blank();
            Say(UiTexts.OnlyInTheChild, onlyInChild.Length);
            foreach (var key in onlyInChild)
            {
                Dump($"  {key}={child[key]}");
            }

            Blank();
            Say(UiTexts.OnlyInTheApp, onlyInParent.Length);
            foreach (var key in onlyInParent)
            {
                Dump($"  {key}={parent[key]}");
            }

            Blank();
            Say(UiTexts.TheChildEnvironmentInFull);
            foreach (var (key, value) in child.OrderBy(pair => pair.Key))
            {
                Dump($"  {key}={value}");
            }

            await ReportChildRedirectionAsync();

            Blank();
            Say(UiTexts.CompareTheEnvironmentByHand);

            Status(UiTexts.ChildEnvironmentCheckDone);
        }
        catch (Exception ex)
        {
            Say(UiTexts.Failed);
            Dump(ex.ToString());
            Status(UiTexts.ChildEnvironmentCheckFailed);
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
            Say(UiTexts.WritePathHeading);

            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add("*");
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is null)
            {
                Say(UiTexts.NoFolderWasChosen);
                Status(UiTexts.WritePathCheckCancelled);
                return;
            }

            var chosen = Path.Combine(folder.Path, ProbeFileName);
            var stamp = Guid.NewGuid().ToString();
            await File.WriteAllTextAsync(chosen, stamp);

            var readBack = File.Exists(chosen) ? await File.ReadAllTextAsync(chosen) : null;

            Say(UiTexts.ChosenPath, chosen);
            Say(UiTexts.ExistsThere, Word(File.Exists(chosen)));
            Say(UiTexts.ContentsReadBack, readBack ?? "-");
            Say(UiTexts.ContentsMatch, Word(readBack == stamp));

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appDataProbe = Path.Combine(localAppData, ProbeFileName);
            await File.WriteAllTextAsync(appDataProbe, stamp);

            Blank();
            Say(UiTexts.LocalAppDataResolvedTo, localAppData);
            Say(UiTexts.WrittenAt, appDataProbe);

            var packageRoot = Path.Combine(
                Path.GetDirectoryName(localAppData.TrimEnd(Path.DirectorySeparatorChar))!,
                "Local", "Packages", Package.Current.Id.FamilyName);
            Say(UiTexts.PackageRoot, packageRoot);
            Say(UiTexts.PackageRootExists, Word(Directory.Exists(packageRoot)));

            foreach (var shadow in FindShadows(packageRoot))
            {
                Say(UiTexts.RedirectedCopy, shadow);
            }

            Blank();
            Say(UiTexts.CheckTheWritePathByHand, folder.Path, ProbeFileName);

            Status(UiTexts.WritePathCheckDone);
        }
        catch (Exception ex)
        {
            Say(UiTexts.Failed);
            Dump(ex.ToString());
            Status(UiTexts.WritePathCheckFailed);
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
            Status(UiTexts.ReportSavedAt, target);
        }
        catch (Exception ex)
        {
            Status(UiTexts.ReportNotSaved, ex.Message);
        }
    }

    public void Report(UiText text) => Say(text);

    private void OnLanguageChosen(object sender, SelectionChangedEventArgs e)
    {
        if (LanguagePicker.SelectedIndex < 0)
        {
            return;
        }

        var chosen = Languages[LanguagePicker.SelectedIndex];

        if (chosen == _language)
        {
            return;
        }

        LanguageChosen?.Invoke(this, chosen);
    }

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
        Say(UiTexts.ChildWriteToLocalAppData);
        Say(UiTexts.StampWritten, stamp);
        Say(UiTexts.InTheContainer, Word(File.Exists(containerPath)), containerPath);

        if (File.Exists(containerPath))
        {
            Say(UiTexts.ChildInheritsTheRedirection);
        }
        else
        {
            Say(UiTexts.ChildWritesOutsideTheContainer, Path.Combine(localAppData, ChildProbeFileName));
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

    private static IEnumerable<string> FindShadows(string packageRoot)
    {
        if (!Directory.Exists(packageRoot))
        {
            yield break;
        }

        IEnumerable<string> matches;
        try
        {
            matches = Directory.EnumerateFiles(packageRoot, ProbeFileName, SearchOption.AllDirectories);
        }
        catch (UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var match in matches)
        {
            yield return match;
        }
    }

    private static UiText Word(bool value) => value ? UiTexts.Yes : UiTexts.No;

    private void Say(UiText text, params object?[] values)
    {
        _report.Add(TextLine.Says(text, values));
        Render();
    }

    private void Dump(string line)
    {
        _report.Add(TextLine.Data(line));
        Render();
    }

    private void Blank() => Dump(string.Empty);

    private void Status(UiText text, params object?[] values)
    {
        _status = TextLine.Says(text, values);
        Render();
    }

    private string ReportText() =>
        string.Join(Environment.NewLine, _report.Select(line => line.In(_language)));

    private void Render()
    {
        OutputText.Text = ReportText();
        StatusText.Text = _status?.In(_language) ?? string.Empty;
    }
}
