using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeetingTranscriber.Processing.Tests.Summaries.ClaudeCode;

internal sealed class FakeClaudeCode
{
    private readonly DirectoryInfo _root;
    private readonly DirectoryInfo _calls;
    private readonly DirectoryInfo _queue;
    private int _queued;

    private FakeClaudeCode(DirectoryInfo folder)
    {
        _root = folder;
        _root.Create();
        _calls = new DirectoryInfo(Path.Combine(_root.FullName, "calls"));
        _calls.Create();
        _queue = new DirectoryInfo(Path.Combine(_root.FullName, "queue"));
        _queue.Create();

        Executable = new FileInfo(Path.Combine(_root.FullName, "claude.cmd"));
        File.WriteAllText(Executable.FullName, GeneratedCommand());
    }

    public FileInfo Executable { get; }

    public IReadOnlyList<Call> Calls => [.. _calls
        .EnumerateFiles("*.json")
        .OrderBy(file => file.Name, StringComparer.Ordinal)
        .Select(file => Read(File.ReadAllText(file.FullName)))];

    private static Call Read(string json)
    {
        var call = JsonSerializer.Deserialize<Call>(json, JsonOptions)!;
        return call with
        {
            Environment = new Dictionary<string, string>(call.Environment, StringComparer.OrdinalIgnoreCase),
        };
    }

    public static FakeClaudeCode In(DirectoryInfo folder) => new(folder);

    public static IReadOnlyDictionary<string, string> MinimalEnvironment() => new Dictionary<string, string>
    {
        ["PATH"] = System.Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
        ["PATHEXT"] = System.Environment.GetEnvironmentVariable("PATHEXT") ?? string.Empty,
        ["SystemRoot"] = System.Environment.GetEnvironmentVariable("SystemRoot") ?? string.Empty,
        ["SystemDrive"] = System.Environment.GetEnvironmentVariable("SystemDrive") ?? string.Empty,
        ["ComSpec"] = System.Environment.GetEnvironmentVariable("ComSpec") ?? string.Empty,
        ["TEMP"] = System.Environment.GetEnvironmentVariable("TEMP") ?? string.Empty,
        ["USERPROFILE"] = System.Environment.GetEnvironmentVariable("USERPROFILE") ?? string.Empty,
    };

    public FakeClaudeCode AnswersVersion(string version)
    {
        File.Delete(RefusedVersionMarker);
        File.WriteAllText(VersionFile, version);
        return this;
    }

    public FakeClaudeCode RefusesVersion()
    {
        File.Delete(VersionFile);
        File.WriteAllText(RefusedVersionMarker, "1");
        return this;
    }

    public FakeClaudeCode Answers(params string[] outputs)
    {
        foreach (var output in outputs)
        {
            Enqueue(new QueuedBehaviour("answer", output, null, null));
        }

        return this;
    }

    public FakeClaudeCode ExitsWith(int code, string standardError)
    {
        Enqueue(new QueuedBehaviour("exit", null, code, standardError));
        return this;
    }

    public FakeClaudeCode TakesForever()
    {
        Enqueue(new QueuedBehaviour("forever", null, null, null));
        return this;
    }

    public static string Envelope(string result, string? sessionId = null, string? model = null)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "result");
            writer.WriteString("subtype", "success");
            writer.WriteBoolean("is_error", false);
            writer.WriteString("result", result);
            if (sessionId is not null)
            {
                writer.WriteString("session_id", sessionId);
            }

            if (model is not null)
            {
                writer.WriteStartObject("modelUsage");
                writer.WriteStartObject(model);
                writer.WriteNumber("outputTokens", 1);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private string GeneratedCommand()
    {
        var folder = _root.FullName;
        var output = AppContext.BaseDirectory;
        var runtimeConfig = Path.Combine(output, "MeetingTranscriber.FakeClaudeCode.runtimeconfig.json");
        var depsFile = Path.Combine(output, "MeetingTranscriber.FakeClaudeCode.deps.json");
        var program = Path.Combine(output, "MeetingTranscriber.FakeClaudeCode.dll");
        foreach (var needed in new[] { runtimeConfig, depsFile, program })
        {
            if (!File.Exists(needed))
            {
                throw new FileNotFoundException($"The fake Claude Code program is missing beside the suite: '{needed}'.");
            }
        }

        var trace = Path.Combine(folder, "trace.log");

        return "@echo off\r\n"
            + $"echo %TIME% claude.cmd started >> \"{trace}\"\r\n"
            + $"\"{DotNetHost()}\" exec --runtimeconfig \"{runtimeConfig}\" --depsfile \"{depsFile}\" \"{program}\" \"{folder}\" %*\r\n"
            + "set \"FAKE_EXIT=%ERRORLEVEL%\"\r\n"
            + $"echo %TIME% claude.cmd finished, dotnet exited with %FAKE_EXIT% >> \"{trace}\"\r\n"
            + "exit /b %FAKE_EXIT%\r\n";
    }

    public string Diagnosis()
    {
        var trace = Path.Combine(_root.FullName, "trace.log");
        return $"The fake at {_root.FullName}: {_calls.GetFiles("*.json").Length} call(s) recorded, "
            + $"{_queue.GetFiles("*.json").Length} behaviour(s) never consumed.\n"
            + "trace.log:\n" + (File.Exists(trace) ? File.ReadAllText(trace) : "(none: claude.cmd was never started)");
    }

    private static string DotNetHost()
    {
        var named = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrWhiteSpace(named) && File.Exists(named))
        {
            return named;
        }

        var runtime = new DirectoryInfo(RuntimeEnvironment.GetRuntimeDirectory());
        var installation = runtime.Parent?.Parent?.Parent
            ?? throw new InvalidOperationException(
                $"'{runtime.FullName}' is not three folders under a dotnet installation. Set DOTNET_HOST_PATH.");
        var host = Path.Combine(installation.FullName, "dotnet.exe");
        return File.Exists(host)
            ? host
            : throw new FileNotFoundException($"There is no dotnet host at '{host}'. Set DOTNET_HOST_PATH.");
    }

    private void Enqueue(QueuedBehaviour behaviour)
    {
        var name = Path.Combine(_queue.FullName, $"{++_queued:D6}.json");
        File.WriteAllText(name, JsonSerializer.Serialize(behaviour, JsonOptions));
    }

    private string VersionFile => Path.Combine(_root.FullName, "version.txt");

    private string RefusedVersionMarker => Path.Combine(_root.FullName, "version-refused");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public sealed record Call(
        IReadOnlyList<string> Arguments,
        IReadOnlyDictionary<string, string> Environment,
        string Workspace,
        IReadOnlyList<string> Files,
        string Prompt);

    private sealed record QueuedBehaviour(string Kind, string? Stdout, int? Code, string? StandardError);
}
