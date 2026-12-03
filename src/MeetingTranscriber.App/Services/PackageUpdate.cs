using System.Runtime.InteropServices;

using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace MeetingTranscriber.App.Services;

// App Installer blocks a launch on an update only behind its own prompt, so the app looks for one itself
// before it opens a window: it installs it, and Windows starts the new version once this process is shut down.
internal static class PackageUpdate
{
    public static async Task<bool> InstallingAsync()
    {
        // Null for a build that did not come from the .appinstaller, such as a development one.
        if (Package.Current.GetAppInstallerInfo()?.Uri is not { } source)
        {
            return false;
        }

        try
        {
            var found = await Package.Current.CheckUpdateAvailabilityAsync();
            if (found.Availability is not (PackageUpdateAvailability.Available or PackageUpdateAvailability.Required))
            {
                return false;
            }

            RegisterApplicationRestart(null, 0);
            var packages = new PackageManager();
            await packages.AddPackageByAppInstallerFileAsync(
                source, AddPackageByAppInstallerOptions.ForceTargetAppShutdown, packages.GetDefaultPackageVolume());
            return true;
        }
        catch (Exception unavailable) when (unavailable is not OutOfMemoryException)
        {
            // The releases folder unreachable or the install refused: this version opens, and the next launch tries again.
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterApplicationRestart(string? commandLine, int flags);
}
