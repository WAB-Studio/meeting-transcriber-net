using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace MeetingTranscriber.Audio.Capture;

public sealed class FollowedProgram : IDisposable
{
    private const uint Synchronize = 0x00100000;

    private const int NothingRunsAsThat = 87;

    private const uint Signalled = 0x00000000;

    private const int Ancestors = 64;

    private readonly SafeProcessHandle? handle;
    private readonly bool exitedAtOpen;
    private readonly int root;
    private readonly Func<IReadOnlyList<AudioProcess>> running;
    private volatile bool treeEnded;

    private FollowedProgram(
        SafeProcessHandle? handle,
        bool exitedAtOpen,
        int root,
        Func<IReadOnlyList<AudioProcess>> running)
    {
        this.handle = handle;
        this.exitedAtOpen = exitedAtOpen;
        this.root = root;
        this.running = running;
    }

    public static FollowedProgram Open(
        AudioProcess program,
        Func<IReadOnlyList<AudioProcess>>? running = null)
    {
        ArgumentNullException.ThrowIfNull(program);

        running ??= AudioProcesses.Running;

        var opened = OpenProcess(Synchronize, false, program.Id);
        if (!opened.IsInvalid)
        {
            return new FollowedProgram(opened, exitedAtOpen: false, program.Id, running);
        }

        var why = Marshal.GetLastWin32Error();
        opened.Dispose();
        return new FollowedProgram(null, exitedAtOpen: why == NothingRunsAsThat, program.Id, running);
    }

    public bool HasExited
    {
        get
        {
            if (exitedAtOpen)
            {
                return true;
            }

            if (handle is null)
            {
                return false;
            }

            if (treeEnded)
            {
                return true;
            }

            try
            {
                if (WaitForSingleObject(handle, 0) != Signalled)
                {
                    return false;
                }
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            try
            {
                treeEnded = !HasDescendants(running());
            }
            catch (AudioCaptureException)
            {
                return false;
            }

            return treeEnded;
        }
    }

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
