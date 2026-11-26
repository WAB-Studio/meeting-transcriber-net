using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;

namespace MeetingTranscriber.Audio.Capture;

// Channel 0 always comes off Windows' process-loopback virtual device (build 20348+, below the
// app's Windows 11 floor): include one program's process tree (the audio usually comes out of a
// child of the window's process), or exclude this application's own tree for the whole machine.
// Not a loopback on the render endpoint: that hands over no packets at all while nothing plays,
// so a quiet stretch came back missing and everything after it moved earlier. A process loopback
// whose targets play nothing hands over silence.
internal static class ProcessLoopback
{
    private const string VirtualDevice = @"VAD\Process_Loopback";

    private const int ProcessLoopbackActivation = 1;
    private const int IncludeTargetProcessTree = 0;
    private const int ExcludeTargetProcessTree = 1;
    private const short VtBlob = 65;

    private static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");

    internal static AudioClient Activate(AudioProcess process) =>
        ActivateOnMta((uint)process.Id, IncludeTargetProcessTree, $"the audio of {process}");

    internal static AudioClient ActivateExcludingSelf() =>
        ActivateOnMta((uint)Environment.ProcessId, ExcludeTargetProcessTree, "this machine's audio");

    private static AudioClient ActivateOnMta(uint processId, int mode, string what)
    {
        AudioClient? client = null;
        ExceptionDispatchInfo? refused = null;

        // ActivateAudioInterfaceAsync completes on an MTA thread; from an STA caller it deadlocks.
        var activating = new Thread(() =>
        {
            try
            {
                client = Activate(processId, mode, what);
            }
            catch (Exception no)
            {
                refused = ExceptionDispatchInfo.Capture(no);
            }
        })
        {
            IsBackground = true,
            Name = $"activating {what}",
        };

        activating.SetApartmentState(ApartmentState.MTA);
        activating.Start();
        activating.Join();

        refused?.Throw();

        return client!;
    }

    private static AudioClient Activate(uint processId, int mode, string what)
    {
        var size = Marshal.SizeOf<ActivationParameters>();
        var parameters = Marshal.AllocHGlobal(size);
        var variant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariant>());

        try
        {
            Marshal.StructureToPtr(
                new ActivationParameters { Type = ProcessLoopbackActivation, TargetProcessId = processId, Mode = mode },
                parameters,
                fDeleteOld: false);
            Marshal.StructureToPtr(
                new PropVariant { vt = VtBlob, blobVal = new Blob { Length = size, Data = parameters } },
                variant,
                fDeleteOld: false);

            var handler = new CompletionHandler();

            Marshal.ThrowExceptionForHR(
                ActivateAudioInterfaceAsync(VirtualDevice, AudioClientId, variant, handler, out var operation));

            if (!handler.Wait(CaptureLoop.StopsWithin))
            {
                throw AudioDeviceWedgedException.NoAnswerFrom(what);
            }

            handler.Dispose();

            try
            {
                operation.GetActivateResult(out var result, out var activated);
                Marshal.ThrowExceptionForHR(result);

                return new AudioClient((IAudioClient)activated);
            }
            finally
            {
                Marshal.ReleaseComObject(operation);
            }
        }
        catch (COMException no)
        {
            throw new AudioCaptureException($"Windows would not hand over {what}: {no.Message}", no);
        }
        finally
        {
            Marshal.FreeHGlobal(variant);
            Marshal.FreeHGlobal(parameters);
        }
    }

    [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = true)]
    private static extern int ActivateAudioInterfaceAsync(
        string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IDisposable
    {
        private readonly ManualResetEventSlim completed = new(initialState: false);

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation) => completed.Set();

        public void Dispose() => completed.Dispose();

        internal bool Wait(TimeSpan timeout) => completed.Wait(timeout);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters
    {
        public int Type;
        public uint TargetProcessId;
        public int Mode;
    }
}
