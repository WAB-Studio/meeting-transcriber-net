using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace MeetingTranscriber.Audio.Capture;

// Whether the program channel 0 follows has ended: its root process has exited and none of the
// processes it started is still running (a browser's window process can go while its audio
// child plays on).
public sealed class FollowedProgram : IDisposable
{
    private const uint Synchronize = 0x00100000;

    private const int NothingRunsAsThat = 87;

    private const uint Signalled = 0x00000000;

    private const int Ancestors = 64;

    private readonly SafeProcessHandle? handle;
    private readonly bool exitedAtOpen;
    private readonly int root;
    private volatile bool treeEnded;

    private FollowedProgram(SafeProcessHandle? handle, bool exitedAtOpen, int root)
    {
        this.handle = handle;
        this.exitedAtOpen = exitedAtOpen;
        this.root = root;
    }

    // A process that refuses to be opened for any other reason is one nothing can say has ended.
    public static FollowedProgram Open(AudioProcess program)
    {
        var opened = OpenProcess(Synchronize, false, program.Id);
        if (!opened.IsInvalid)
        {
            return new FollowedProgram(opened, exitedAtOpen: false, program.Id);
        }

        var why = Marshal.GetLastWin32Error();
        opened.Dispose();
        return new FollowedProgram(null, exitedAtOpen: why == NothingRunsAsThat, program.Id);
    }

    public bool HasExited
    {
        get
        {
            if (exitedAtOpen || treeEnded)
            {
                return true;
            }

            if (handle is null)
            {
                return false;
            }

            try
            {
                if (WaitForSingleObject(handle, 0) != Signalled)
                {
                    return false;
                }

                treeEnded = !HasDescendants(AudioProcesses.Running());
            }
            catch (Exception unknown) when (unknown is ObjectDisposedException or AudioCaptureException)
            {
                return false;
            }

            return treeEnded;
        }
    }

    // Walks up from every process: the root itself is gone, so its children are found by the
    // parent id they still carry.
    private bool HasDescendants(IReadOnlyList<AudioProcess> processes)
    {
        var byId = processes.ToLookup(process => process.Id);

        bool Descends(AudioProcess process)
        {
            var above = process.StartedBy;

            for (var step = 0; step < Ancestors; step++)
            {
                if (above == root)
                {
                    return true;
                }

                var parent = byId[above].FirstOrDefault();
                if (parent is null || parent.StartedBy == above || above == process.Id)
                {
                    return false;
                }

                above = parent.StartedBy;
            }

            return false;
        }

        return processes.Any(process => process.Id != root && Descends(process));
    }

    public void Dispose() => handle?.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(
        uint access,
        [MarshalAs(UnmanagedType.Bool)] bool inherit,
        int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeHandle handle, uint milliseconds);
}
