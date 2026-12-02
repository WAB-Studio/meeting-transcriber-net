using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MeetingTranscriber.UiProbe;

// The application, running for as long as this object lives. Activated through the shell, because
// a directly started exe has no package identity (different corpus location, no resources) and
// activation is what hands back the process id. Dispose kills a process tree, so a process that
// predates the activation is refused: it is not ours to close.
internal sealed class LaunchedApp : IDisposable
{
    private const uint SmtoAbortIfHung = 0x0002;

    private static readonly TimeSpan ToOpenAWindow = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan ToShutDown = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan ToReadImage = TimeSpan.FromSeconds(10);

    private readonly Process _process;

    private readonly Leash? _leash;

    private LaunchedApp(Process process, string appUserModelId, string runningFrom)
    {
        _process = process;
        AppUserModelId = appUserModelId;
        RunningFrom = runningFrom;
        Windows = new AppWindows(process.Id);

        // First, so a probe killed from here on cannot leave the window behind.
        _leash = Leash.Attach(process, out var warning);
        LeashWarning = warning;
    }

    internal string AppUserModelId { get; }

    internal AppWindows Windows { get; }

    internal int ProcessId => _process.Id;

    // Why the application would outlive a killed probe; the host says it where its reader looks.
    internal string? LeashWarning { get; }

    // What Windows actually started (the registered layout, not necessarily the last build). Read
    // once at launch: it cannot be read from a process that has exited.
    internal string RunningFrom { get; }

    internal bool HasGone
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch (Exception unreadable) when (unreadable is InvalidOperationException or Win32Exception)
            {
                return true;
            }
        }
    }

    // `, with exit code 0xC000027B` (a XAML fail-fast, for instance), or nothing.
    internal string ExitDescription => ExitDescriptionOf(_process);

    internal static LaunchedApp Start(string aumid, string arguments)
    {
        var manager = (Native.IApplicationActivationManager)Activator.CreateInstance(typeof(Native.ApplicationActivationManager))!;

        var asked = DateTime.Now;
        var outcome = manager.ActivateApplication(aumid, arguments, options: 0, out var id);
        if (outcome != 0)
        {
            throw new ProbeException(
                $"Windows would not start {aumid} (0x{outcome:X8}), which is the identity in this "
                + "checkout's build output. Either nothing is registered under it, or what is "
                + "registered under it is a layout that has since been deleted. Register this "
                + "checkout's build output — see docs/ui-probe.md.");
        }

        Process process;
        try
        {
            process = Process.GetProcessById((int)id);
        }
        catch (ArgumentException)
        {
            throw new ProbeException(
                $"{aumid} was activated as process {id} and had gone before it could be read. "
                + $"The application started and stopped{ExitDescriptionOf(id)}, which is a crash on launch.");
        }

        var since = StartTimeOf(process);
        if (since < asked)
        {
            process.Dispose();
            throw new ProbeException(
                $"Activation handed back process {id}, which has been running since "
                + $"{since:yyyy-MM-dd HH:mm:ss} — before this probe asked for anything. It only "
                + "drives, and only closes, an application it started itself. Close that one and "
                + "run again.");
        }

        try
        {
            return new LaunchedApp(process, aumid, ImageOf(process));
        }
        catch
        {
            // Running and owned by nothing until the constructor returns.
            ForceKill(process);
            process.Dispose();
            throw;
        }
    }

    internal void WaitForWindow() => Windows.WaitForContent(ToOpenAWindow);

    // Ends the application the way a crash does, to probe what the next start finds. The death is
    // waited for: carrying on while it lives would let Dispose close it politely and finish the
    // very save this meant to interrupt. Only the root process is waited on.
    internal void Kill()
    {
        if (HasGone)
        {
            throw new ProbeException("The application is not running any more, so there is nothing left to kill.");
        }

        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception beyondUs) when (beyondUs is InvalidOperationException or COMException or Win32Exception)
        {
            if (!HasGone)
            {
                throw new ProbeException($"The application (process {_process.Id}) would not be killed: {beyondUs.Message}");
            }
        }

        if (!_process.WaitForExit(ToShutDown))
        {
            throw new ProbeException(
                $"The application (process {_process.Id}) was killed and was still running "
                + $"{ToShutDown.TotalSeconds:0} seconds later, so nothing after this is about a "
                + "process that died.");
        }
    }

    // WM_CLOSE to every window so the application can finish writing, then kill.
    public void Dispose()
    {
        try
        {
            if (_process.HasExited)
            {
                return;
            }

            // Every handle read before the first close: closing one window closes the rest.
            var handles = Windows.All().Select(AppWindows.Handle).Where(one => one != IntPtr.Zero).ToList();
            foreach (var handle in handles)
            {
                Native.SendMessageTimeout(
                    handle, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero, SmtoAbortIfHung, (uint)ToShutDown.TotalMilliseconds, out _);
            }

            if (handles.Count == 0 || !_process.WaitForExit(ToShutDown))
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(ToShutDown);
            }
        }
        catch (Exception ending) when (ending is not (OutOfMemoryException or StackOverflowException))
        {
            ForceKill(_process);
        }
        finally
        {
            // After the polite close: closing the job handle is itself a kill.
            _leash?.Dispose();
            _process.Dispose();
        }
    }

    private static void ForceKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception beyondUs) when (beyondUs is InvalidOperationException or COMException or Win32Exception)
        {
            Console.Error.WriteLine($"The application (process {process.Id}) would not close.");
        }
    }

    private static string ExitDescriptionOf(Process process)
    {
        try
        {
            return process.HasExited ? $", with exit code 0x{(uint)process.ExitCode:X8}" : string.Empty;
        }
        catch (Exception unreadable) when (unreadable is InvalidOperationException or Win32Exception)
        {
            return string.Empty;
        }
    }

    // For a process gone before a Process could be made of it.
    private static string ExitDescriptionOf(uint id)
    {
        var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, id);
        if (handle == IntPtr.Zero)
        {
            return ", and Windows would not say with what exit code";
        }

        try
        {
            return Native.GetExitCodeProcess(handle, out var code) ? $", with exit code 0x{code:X8}" : string.Empty;
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }

    // Asked of the kernel, not Process.MainModule: right after activation the module list holds only
    // ntdll.dll and answers, confidently, with a path in System32.
    private static string ImageOf(Process process)
    {
        var image = Poll.Until(ToReadImage, () =>
        {
            try
            {
                var path = new StringBuilder(1024);
                var length = (uint)path.Capacity;

                return Native.QueryFullProcessImageName(process.Handle, 0, path, ref length) ? path.ToString(0, (int)length) : null;
            }
            catch (Exception notYet) when (notYet is InvalidOperationException or Win32Exception)
            {
                return null;
            }
        });

        return image ?? throw new ProbeException(
            $"Process {process.Id} would not say what it is running within "
            + $"{ToReadImage.TotalSeconds:0} seconds. The application started and stopped"
            + $"{ExitDescriptionOf(process)}, which is a crash on launch.");
    }

    // Unreadable is not "started before we asked", or every run would be refused.
    private static DateTime StartTimeOf(Process process)
    {
        try
        {
            return process.StartTime;
        }
        catch (Exception unreadable) when (unreadable is InvalidOperationException or Win32Exception)
        {
            return DateTime.MaxValue;
        }
    }
}
