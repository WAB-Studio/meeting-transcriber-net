using System.IO;
using System.Reflection;

namespace MeetingTranscriber.UiProbe;

// Refuses once the running copy of this tool predates its sources. The server runs a published copy
// under bin/mcp, which `dotnet build` never writes, so a forgotten publish would otherwise answer
// with yesterday's tool. Sources are this project and every ProjectReference behind it; asked live,
// because a publish becomes owed the moment a file is saved.
internal sealed class ProbeBuild
{
    private const string ProbeProject = "MeetingTranscriber.UiProbe";

    private readonly IReadOnlyList<string> _projects;

    private readonly string _runningFrom;

    private readonly DateTime _built;

    private ProbeBuild(IReadOnlyList<string> projects, string runningFrom, DateTime built)
    {
        _projects = projects;
        _runningFrom = runningFrom;
        _built = built;
    }

    internal static ProbeBuild Current(Repository repository)
    {
        // The entry assembly, not the apphost, which is copied rather than compiled.
        var running = Assembly.GetEntryAssembly()?.Location is { Length: > 0 } assembly
            ? assembly
            : Environment.ProcessPath ?? AppContext.BaseDirectory;

        var sources = Path.Combine(repository.Root, "tools", ProbeProject);
        if (!Directory.Exists(sources))
        {
            throw new ProbeException(
                $"There is no probe project at {sources}, so there is no way to tell whether the "
                + "copy of this tool that is running is the one this checkout describes.");
        }

        return new ProbeBuild(
            Sources.ProjectFolders(sources),
            running,
            NewestAssemblyWrite(Path.GetDirectoryName(running) ?? AppContext.BaseDirectory, running));
    }

    // The newest assembly beside the running one, not its own stamp: publish keeps compile times,
    // and a body-only edit in a referenced project does not recompile this one (reference
    // assemblies), so its own stamp would never move and the refusal could never lift.
    private static DateTime NewestAssemblyWrite(string layout, string running)
    {
        var newest = File.GetLastWriteTimeUtc(running);

        foreach (var assembly in Directory.EnumerateFiles(layout, "*.dll"))
        {
            var written = File.GetLastWriteTimeUtc(assembly);
            if (written > newest)
            {
                newest = written;
            }
        }

        return newest;
    }

    internal void EnsureCurrent()
    {
        if (Sources.NewestUnder(_projects, Sources.ToolFileKinds) is not { } newest || newest.Written <= _built)
        {
            return;
        }

        throw new ProbeException(
            $"This probe is running a build from before {Path.GetFileName(newest.Path)} was last "
            + "edited, so nothing it says is about the tool as it is now. What is running is "
            + $"{_runningFrom}, built {_built.ToLocalTime():yyyy-MM-dd HH:mm:ss}, and that file was "
            + $"written {newest.Written.ToLocalTime():yyyy-MM-dd HH:mm:ss}. End this session, "
            + "publish the tool, and open a new one — `dotnet publish "
            + "tools/MeetingTranscriber.UiProbe -c Debug -o tools/MeetingTranscriber.UiProbe/bin/mcp` "
            + "— in that order, because a connected server holds that copy open and the publish "
            + "fails on it. See docs/ui-probe.md.");
    }
}
