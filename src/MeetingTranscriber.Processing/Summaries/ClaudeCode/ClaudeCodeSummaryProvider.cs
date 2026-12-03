using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MeetingTranscriber.Processing.Summaries.ClaudeCode;

// Runs Claude Code headless on the person's own plan; every run spends their quota. Optional:
// nothing but summaries depends on it being installed.
public sealed class ClaudeCodeSummaryProvider(
    Func<FileInfo?> whereItIs,
    IReadOnlyDictionary<string, string> environment,
    DirectoryInfo workspaces,
    TimeSpan longestRun) : ISummaryProvider
{
    private const string ProviderName = "claude-code";

    public const string Model = "sonnet";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(30);

    // Nothing from the meeting is an argument (the prompt goes on standard input), and no tools.
    private static IReadOnlyList<string> ArgumentsForARun(string model, string? effort) =>
    [
        "-p",
        "--output-format", "json",
        "--model", model,
        .. effort is null ? Array.Empty<string>() : ["--effort", effort],
        "--tools", string.Empty,
        "--strict-mcp-config",
        "--setting-sources", "project",
        "--no-session-persistence",
    ];

    // An allowlist, never the parent minus a blocklist, so no API key or proxy setting leaks into
    // a run. CLAUDE_CONFIG_DIR is a path: without it a moved configuration reads as signed out.
    private static readonly string[] AllowedEnvironmentNames =
    [
        "SystemRoot", "windir", "SystemDrive", "ComSpec", "PATH", "PATHEXT", "TEMP", "TMP",
        "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "ProgramData",
        "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles",
        "CommonProgramFiles(x86)", "OS", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS",
        "USERNAME", "USERDOMAIN", "COMPUTERNAME", "CLAUDE_CONFIG_DIR",
    ];

    private static readonly UTF8Encoding NoBom = new(false);

    public static ClaudeCodeSummaryProvider OnThisMachine(Func<FileInfo?> whereItIs, DirectoryInfo? workspaces = null) => new(
        whereItIs,
        OnlyAllowed(Environment.GetEnvironmentVariables()),
        workspaces ?? new DirectoryInfo(Path.Combine(Path.GetTempPath(), "meeting-transcriber-summaries")),
        RunTimeout);

    public string Name => ProviderName;

    public async Task<SummaryAvailability> IsAvailableAsync(CancellationToken stopping) =>
        (await CheckAsync(stopping).ConfigureAwait(false)).Availability;

    public Task<SummaryProviderAnswer> ExtractAsync(ExtractionRequest request, CancellationToken stopping) => AnswerAsync(
        request.Model ?? Model,
        request.Effort,
        [
            ("instructions.md", request.Instructions),
            ("schema.md", request.Schema.Document),
            ("meeting.json", NoBom.GetString(request.Input.Bytes())),
            .. request.Correction is { } correction
                ? [("previous-output.json", NoBom.GetString(correction.PreviousOutput)), ("what-was-wrong.md", correction.Feedback)]
                : Array.Empty<(string, string)>(),
        ],
        stopping);

    public Task<SummaryProviderAnswer> AskAsync(Question question, CancellationToken stopping) => AnswerAsync(
        question.Model,
        question.Effort,
        [("instructions.md", question.Instructions), ("meeting.json", question.Input)],
        stopping);

    private async Task<SummaryProviderAnswer> AnswerAsync(
        string model, string? effort, IEnumerable<(string Name, string Content)> files, CancellationToken stopping)
    {
        var checkedOnce = await CheckAsync(stopping).ConfigureAwait(false);
        if (checkedOnce.Availability.Is != Availability.Answers)
        {
            return new SummaryProviderAnswer.NotAvailable(
                checkedOnce.Availability.Said ?? "Claude Code is not available.");
        }

        var executable = checkedOnce.Executable!;

        if (MemoryAbove(workspaces, environment) is { } memory)
        {
            return new SummaryProviderAnswer.MemoryInTheWay(
                $"A Claude Code memory file sits above where this run would work, at '{memory.FullName}', "
                + "and Claude Code would have read it into the summary. Nothing was sent. "
                + "Move or delete that file and summarise again.",
                memory.FullName);
        }

        var workspace = ClaudeCodeWorkspace.Build(workspaces, files);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(longestRun);

            ProcessResult result;
            try
            {
                result = await RunAsync(
                    executable, ArgumentsForARun(model, effort), workspace.Folder, workspace.Prompt, timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
            {
                return new SummaryProviderAnswer.DidNotAnswer(
                    $"Claude Code did not answer within {longestRun}.");
            }
            catch (Win32Exception exception)
            {
                return new SummaryProviderAnswer.DidNotAnswer($"Claude Code did not start: {exception.Message}");
            }

            if (result.ExitCode != 0)
            {
                return new SummaryProviderAnswer.DidNotAnswer(
                    $"Claude Code exited with code {result.ExitCode}: {FirstLine(result.StandardError, 200)}");
            }

            return ClaudeCodeEnvelope.Read(result.StandardOutput, checkedOnce.Availability.Version!, model);
        }
        finally
        {
            ClaudeCodeWorkspace.TryDelete(workspace.Folder);
        }
    }

    public FileInfo? MemoryFileInTheWay() => MemoryAbove(workspaces, environment);

    // --setting-sources project does not stop Claude Code reading a CLAUDE.md from an ancestor of
    // its working directory (measured on 2.1.285), so a run under one is refused. The person's own
    // user-level CLAUDE.md is not counted.
    private static FileInfo? MemoryAbove(
        DirectoryInfo workspaces, IReadOnlyDictionary<string, string> environment)
    {
        string? Named(string name) => environment
            .FirstOrDefault(one => string.Equals(one.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

        var configuration = Named("CLAUDE_CONFIG_DIR") is { Length: > 0 } configured
            ? configured
            : Named("USERPROFILE") is { Length: > 0 } profile
                ? Path.Combine(profile, ".claude")
                : null;

        var own = configuration is null
            ? null
            : Path.GetFullPath(Path.Combine(configuration, "CLAUDE.md"));

        string[] places = ["CLAUDE.md", "CLAUDE.local.md", Path.Combine(".claude", "CLAUDE.md")];

        for (var folder = workspaces; folder is not null; folder = folder.Parent)
        {
            foreach (var place in places)
            {
                var file = new FileInfo(Path.Combine(folder.FullName, place));

                if (file.Exists
                    && !string.Equals(file.FullName, own, StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
        }

        return null;
    }

    private readonly record struct Checked(SummaryAvailability Availability, FileInfo? Executable);

    private async Task<Checked> CheckAsync(CancellationToken stopping)
    {
        var executable = whereItIs();
        if (executable is null || !executable.Exists)
        {
            return new Checked(
                new SummaryAvailability(
                    Availability.NotOnThisMachine, null, "Claude Code was not found on this machine."),
                null);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(VersionTimeout);
        try
        {
            var result = await RunAsync(
                executable, ["--version"], workingDirectory: null, standardInput: null, timeout.Token)
                .ConfigureAwait(false);

            if (result.ExitCode != 0)
            {
                return new Checked(
                    new SummaryAvailability(
                        Availability.DoesNotAnswer, null,
                        $"Claude Code exited with code {result.ExitCode} asking its version."),
                    null);
            }

            return new Checked(
                new SummaryAvailability(Availability.Answers, FirstLine(result.StandardOutput, 200), null),
                executable);
        }
        catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
        {
            return new Checked(
                new SummaryAvailability(
                    Availability.DoesNotAnswer, null, "Claude Code did not answer --version in time."),
                null);
        }
        catch (Win32Exception exception)
        {
            return new Checked(
                new SummaryAvailability(
                    Availability.DoesNotAnswer, null, $"Claude Code did not start: {exception.Message}"),
                null);
        }
    }

    internal static IReadOnlyDictionary<string, string> OnlyAllowed(IDictionary parentEnvironment)
    {
        var kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in parentEnvironment)
        {
            if (entry.Key is string name
                && entry.Value is string value
                && AllowedEnvironmentNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                kept[name] = value;
            }
        }

        return kept;
    }

    private async Task<ProcessResult> RunAsync(
        FileInfo executable,
        IReadOnlyList<string> arguments,
        DirectoryInfo? workingDirectory,
        string? standardInput,
        CancellationToken token)
    {
        var startInfo = new ProcessStartInfo(executable.FullName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
            StandardInputEncoding = standardInput is not null ? NoBom : null,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.EnvironmentVariables.Clear();
        foreach (var (name, value) in environment)
        {
            startInfo.EnvironmentVariables[name] = value;
        }

        if (workingDirectory is not null)
        {
            startInfo.WorkingDirectory = workingDirectory.FullName;
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var stdout = new MemoryStream();
        var stderr = new MemoryStream();
        var copyStdout = CopyAsync(process.StandardOutput.BaseStream, stdout);
        var copyStderr = CopyAsync(process.StandardError.BaseStream, stderr);
        var writeStdin = standardInput is null
            ? Task.CompletedTask
            : WriteStandardInputAsync(process, standardInput);

        using var registration = token.Register(() => TryKill(process));
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await Task.WhenAll(writeStdin, copyStdout, copyStderr).ConfigureAwait(false);
        }

        token.ThrowIfCancellationRequested();

        return new ProcessResult(process.ExitCode, stdout.ToArray(), stderr.ToArray());
    }

    private static async Task WriteStandardInputAsync(Process process, string content)
    {
        try
        {
            await process.StandardInput.WriteAsync(content).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException)
        {
            // The process exited before reading all of its input; its exit code says what happened.
        }
    }

    private static async Task CopyAsync(Stream from, Stream to)
    {
        try
        {
            await from.CopyToAsync(to).ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception gone) when (gone is InvalidOperationException or Win32Exception)
        {
        }
    }

    private static string FirstLine(byte[] bytes, int maxLength)
    {
        var text = NoBom.GetString(bytes);
        var newline = text.IndexOfAny(['\r', '\n']);
        var line = (newline >= 0 ? text[..newline] : text).Trim();
        return line.Length > maxLength ? line[..maxLength] : line;
    }

    private readonly record struct ProcessResult(int ExitCode, byte[] StandardOutput, byte[] StandardError);
}
