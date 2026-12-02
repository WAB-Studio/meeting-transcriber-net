using System.IO;

namespace MeetingTranscriber.UiProbe;

// Refuses a window built before the code on disk: Windows starts the registered layout, which
// `dotnet build` does not re-register, and nothing about a stale window looks stale. The build
// stamp is read once at launch, because what a window can contain is fixed when its process
// starts. Blind spot by design: Package.appxmanifest needs a re-registration, not a build, so
// watching it would give a refusal no build can lift.
internal sealed class Freshness
{
    private readonly IReadOnlyList<string> _projects;

    private readonly string _runningFrom;

    private readonly DateTime _built;

    private Freshness(IReadOnlyList<string> projects, string runningFrom, DateTime built)
    {
        _projects = projects;
        _runningFrom = runningFrom;
        _built = built;
    }

    internal static Freshness Of(Repository repository, string runningFrom)
    {
        // The assembly, not the apphost, which is copied rather than compiled.
        var compiled = Path.ChangeExtension(runningFrom, ".dll");

        return new Freshness(
            Sources.ProjectFolders(repository.AppFolder),
            runningFrom,
            File.GetLastWriteTimeUtc(File.Exists(compiled) ? compiled : runningFrom));
    }

    internal void EnsureCurrent()
    {
        if (Sources.NewestUnder(_projects, Sources.AppFileKinds) is not { } newest || newest.Written <= _built)
        {
            return;
        }

        throw new ProbeException(
            $"The window is showing code from before {Path.GetFileName(newest.Path)} was last "
            + $"edited. What Windows started is {_runningFrom}, built "
            + $"{_built.ToLocalTime():yyyy-MM-dd HH:mm:ss}, and that file was written "
            + $"{newest.Written.ToLocalTime():yyyy-MM-dd HH:mm:ss}. Close the application, build "
            + "it, and start it again — in that order, because a running application holds its own "
            + "assemblies open and the build fails on them. If the build output has never been "
            + "registered, see docs/ui-probe.md.");
    }
}
