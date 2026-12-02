using System.IO;
using System.Runtime.InteropServices;

using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace MeetingTranscriber.UiProbe;

internal sealed record Registration(string AppUserModelId, string InstalledPath);

// The checkout the probe is about and the AUMID Windows registered from it. Found from the working
// directory first, then from this assembly (a server starts from a directory nobody chose). Public
// so UiProbe.Tests can reach RootAbove.
public sealed record Repository(string Root, string AppFolder, string AppUserModelId)
{
    private const string Solution = "MeetingTranscriber.slnx";

    private const string AppProject = "MeetingTranscriber.App";

    internal static Repository Find()
    {
        var root = RootAbove(Environment.CurrentDirectory)
            ?? RootAbove(AppContext.BaseDirectory)
            ?? throw new ProbeException(
                $"Neither {Environment.CurrentDirectory} nor {AppContext.BaseDirectory} is inside "
                + "the repository, so there is no application to start.");

        var appFolder = Path.Combine(root, "src", AppProject);

        return Directory.Exists(appFolder)
            ? new Repository(root, appFolder, RegisteredAppUserModelId(root))
            : throw new ProbeException($"There is no application project at {appFolder}.");
    }

    // A registration belongs to the machine, not to a folder: two checkouts with the same package
    // identity share one, and activation opens whichever registered last.
    internal void EnsureRunsFromCheckout(string runningFrom)
    {
        if (IsInside(runningFrom, Root))
        {
            return;
        }

        throw new ProbeException(
            $"{AppUserModelId} is registered to {runningFrom}, which is not inside {Root} — the "
            + "checkout this probe is reading. A package registration belongs to the machine and "
            + "not to a folder, so that identity is one registration between the two of them: "
            + "either this checkout has no package of its own, or the other one has taken the same "
            + "name. Give this checkout a package under a name nobody else is using and register "
            + "it — see docs/ui-probe.md.");
    }

    // Asked of Windows rather than guessed from bin/, which holds a manifest per configuration.
    // Built from the family name and the manifest's application id instead of the async WinRT
    // GetAppListEntries, which would deadlock on the dispatcher thread every verb runs on.
    // Read once: a running package's registration cannot move (Windows refuses with 0x80073D02).
    private static string RegisteredAppUserModelId(string root)
    {
        var found = new List<Registration>();
        foreach (var package in CurrentUserPackages())
        {
            if (InstalledPathOf(package) is not { } installed || !IsInside(installed, root))
            {
                continue;
            }

            var manifest = Path.Combine(installed, "AppxManifest.xml");
            if (!File.Exists(manifest))
            {
                continue;
            }

            try
            {
                found.Add(new Registration($"{package.Id.FamilyName}!{ApplicationId.FromManifest(manifest)}", installed));
            }
            catch (ProbeException)
            {
                // A half-written manifest is skipped like a missing one.
            }
        }

        return found switch
        {
            [] => throw new ProbeException(
                $"Windows has no package registered from {root}, so there is nothing of this "
                + "checkout's to start. Build the application and register its output — see "
                + "docs/ui-probe.md."),

            [var only] => only.AppUserModelId,

            _ => throw new ProbeException(
                $"Windows has {found.Count} packages registered from inside {root} — "
                + string.Join(", ", found.Select(one => $"{one.AppUserModelId} at {one.InstalledPath}"))
                + " — so which one this probe is about is not something it can decide. Remove the ones "
                + "that are not wanted: see docs/ui-probe.md."),
        };
    }

    // Materialised here so a COM failure surfaces inside this catch. The empty SID is the current
    // user, which needs no elevation.
    private static IReadOnlyList<Package> CurrentUserPackages()
    {
        try
        {
            return new PackageManager().FindPackagesForUser(string.Empty).ToList();
        }
        catch (Exception refused) when (refused is UnauthorizedAccessException or COMException or InvalidOperationException)
        {
            throw new ProbeException(
                "Windows would not say what this user has registered, so there is no way to tell "
                + $"which package belongs to this checkout: {refused.Message}");
        }
    }

    // Null when a package will not say; a deleted worktree's registration answers blank.
    private static string? InstalledPathOf(Package package)
    {
        try
        {
            return package.InstalledPath is { Length: > 0 } installed ? installed : null;
        }
        catch (Exception unreadable) when (unreadable is InvalidOperationException or COMException or FileNotFoundException)
        {
            return null;
        }
    }

    private static bool IsInside(string path, string root)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);

        return full.Equals(top, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // The folder holding the solution, or null outside any checkout.
    public static string? RootAbove(string start)
    {
        for (var here = new DirectoryInfo(start); here is not null; here = here.Parent)
        {
            if (File.Exists(Path.Combine(here.FullName, Solution)))
            {
                return here.FullName;
            }
        }

        return null;
    }
}
