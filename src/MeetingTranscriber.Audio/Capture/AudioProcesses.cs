using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace MeetingTranscriber.Audio.Capture;

public static class AudioProcesses
{
    private const uint SnapshotOfProcesses = 0x00000002;

    private const int WalkedThemAll = 18;

    private const int Ancestors = 64;

    private static readonly IntPtr NoSnapshot = new(-1);

    public static IReadOnlyList<AudioProcess> Running()
    {
        var snapshot = CreateToolhelp32Snapshot(SnapshotOfProcesses, 0);
        if (snapshot == NoSnapshot)
        {
            throw new AudioCaptureException(
                "Windows would not say what is running, so there is no program to follow.",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }

        try
        {
            var running = new List<AudioProcess>();
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };

            for (var more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
            {
                running.Add(new AudioProcess(
                    (int)entry.ProcessId,
                    Path.GetFileNameWithoutExtension(entry.ExeFile),
                    (int)entry.ParentProcessId));
            }

            var stopped = Marshal.GetLastWin32Error();
            if (stopped != WalkedThemAll)
            {
                throw new AudioCaptureException(
                    "Windows stopped part way through saying what is running, so there is no telling "
                    + "which program owns which.",
                    new Win32Exception(stopped));
            }

            return running;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    public static AudioProcess Choose(IReadOnlyList<AudioProcess> processes, string wanted)
    {
        ArgumentNullException.ThrowIfNull(processes);

        if (string.IsNullOrWhiteSpace(wanted))
        {
            throw new AudioCaptureException("Say which program to follow, by name or by process id.");
        }

        if (int.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return processes.FirstOrDefault(process => process.Id == id)
                ?? throw new AudioCaptureException($"Nothing is running as process {id}.");
        }

        var named = processes
            .Where(process => process.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (named.Length == 0)
        {
            named = processes
                .Where(process => process.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        }

        var roots = Roots(named, processes);

        return roots.Length switch
        {
            1 => roots[0],
            0 => throw new AudioCaptureException($"Nothing running here is called '{wanted}'."),
            _ => throw new AudioCaptureException(
                $"'{wanted}' names {roots.Length} programs: {Names(roots)}. Say which by its process id."),
        };
    }

    private static AudioProcess[] Roots(AudioProcess[] named, IReadOnlyList<AudioProcess> processes)
    {
        var matched = named.Select(process => process.Id).ToHashSet();
        var byId = processes.ToLookup(process => process.Id);

        return [.. named.Where(process => !Ancestry(process, byId).Any(above => matched.Contains(above.Id)))];
    }

    internal static AudioProcess RootOf(AudioProcess process, ILookup<int, AudioProcess> byId) =>
        Ancestry(process, byId)
            .LastOrDefault(above => above.Name.Equals(process.Name, StringComparison.OrdinalIgnoreCase))
        ?? process;

    internal static IEnumerable<AudioProcess> Ancestry(AudioProcess process, ILookup<int, AudioProcess> byId)
    {
        var above = process.StartedBy;

        for (var step = 0; step < Ancestors; step++)
        {
            if (above == process.Id)
            {
                yield break;
            }

            var parent = byId[above].FirstOrDefault();
            if (parent is null)
            {
                yield break;
            }

            yield return parent;

            if (parent.StartedBy == above)
            {
                yield break;
            }

            above = parent.StartedBy;
        }
    }

    private static string Names(IReadOnlyList<AudioProcess> processes) =>
        string.Join(", ", processes.Select(process => process.ToString()));

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClass;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }
}
