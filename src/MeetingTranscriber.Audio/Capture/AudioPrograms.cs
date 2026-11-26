using System.Runtime.InteropServices;
using System.Text;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Capture;

public sealed record ProgramWindow(int Process, string Title);

public sealed record OfferedProgram(AudioProcess Process, string Title);

public static class AudioPrograms
{
    private const int OwnerWindow = 4;
    private const int ExtendedStyle = -20;
    private const long ToolWindow = 0x00000080;
    private const int Cloaked = 14;

    private const string StoreFrame = "ApplicationFrameHost";

    private delegate bool WindowVisit(IntPtr window, IntPtr state);

    public static IReadOnlyList<OfferedProgram> Group(
        IReadOnlyList<AudioProcess> running,
        IReadOnlyList<ProgramWindow> windows,
        IReadOnlySet<int> playing,
        int self,
        int shell)
    {
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(playing);

        var byId = running.ToLookup(process => process.Id);

        bool NeverOffered(AudioProcess process) => process.Id == self || process.Id == shell;

        var windowed = new Dictionary<int, OfferedProgram>();

        foreach (var window in windows)
        {
            if (byId[window.Process].FirstOrDefault() is not { } owner
                || NeverOffered(owner)
                || owner.Name.Equals(StoreFrame, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var root = AudioProcesses.RootOf(owner, byId);
            if (!NeverOffered(root))
            {
                windowed.TryAdd(root.Id, new OfferedProgram(root, window.Title));
            }
        }

        var alone = new Dictionary<int, OfferedProgram>();
        var windowedRoots = windowed.Keys.ToHashSet();

        foreach (var id in playing)
        {
            if (byId[id].FirstOrDefault() is not { } player || NeverOffered(player))
            {
                continue;
            }

            var root = AudioProcesses.RootOf(player, byId);
            if (NeverOffered(root) || FoldsInto(player, byId, windowedRoots, NeverOffered))
            {
                continue;
            }

            alone.TryAdd(root.Id, new OfferedProgram(root, string.Empty));
        }

        return
        [
            .. windowed.Values,
            .. alone.Values
                .OrderBy(program => program.Process.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(program => program.Process.Id),
        ];
    }

    public static IReadOnlyList<OfferedProgram> List()
    {
        var running = AudioProcesses.Running();
        var windows = VisibleWindows();
        var playing = DeviceEnquiry.Answering(DeviceQuestion.ProgramsPlaying, ProcessesPlaying);

        GetWindowThreadProcessId(GetShellWindow(), out var shell);

        return Group(running, windows, playing, Environment.ProcessId, (int)shell);
    }

    private static bool FoldsInto(
        AudioProcess player,
        ILookup<int, AudioProcess> byId,
        HashSet<int> windowedRoots,
        Func<AudioProcess, bool> neverOffered)
    {
        foreach (var step in new[] { player }.Concat(AudioProcesses.Ancestry(player, byId)))
        {
            if (neverOffered(step))
            {
                return false;
            }

            if (windowedRoots.Contains(AudioProcesses.RootOf(step, byId).Id))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<int> ProcessesPlaying()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var ids = new HashSet<int>();

            foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (endpoint)
                {
                    var sessions = endpoint.AudioSessionManager.Sessions;

                    for (var index = 0; index < sessions.Count; index++)
                    {
                        using var session = sessions[index];

                        try
                        {
                            if (session.GetProcessID != 0
                                && session.State != AudioSessionState.AudioSessionStateExpired)
                            {
                                ids.Add((int)session.GetProcessID);
                            }
                        }
                        catch (COMException)
                        {
                        }
                    }
                }
            }

            return ids;
        }
        catch (COMException refused)
        {
            throw new AudioCaptureException(
                $"Windows would not answer about what is playing: {refused.Message}", refused);
        }
    }

    private static List<ProgramWindow> VisibleWindows()
    {
        var found = new List<ProgramWindow>();

        EnumWindows(
            (window, _) =>
            {
                if (!IsWindowVisible(window)
                    || GetWindow(window, OwnerWindow) != IntPtr.Zero
                    || (GetWindowLongPtr(window, ExtendedStyle).ToInt64() & ToolWindow) != 0
                    || (DwmGetWindowAttribute(window, Cloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0))
                {
                    return true;
                }

                var length = GetWindowTextLength(window);
                if (length == 0)
                {
                    return true;
                }

                var title = new StringBuilder(length + 1);
                if (GetWindowText(window, title, title.Capacity) == 0)
                {
                    return true;
                }

                GetWindowThreadProcessId(window, out var process);
                found.Add(new ProgramWindow((int)process, title.ToString()));
                return true;
            },
            IntPtr.Zero);

        return found;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowVisit visit, IntPtr state);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, int relation);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
