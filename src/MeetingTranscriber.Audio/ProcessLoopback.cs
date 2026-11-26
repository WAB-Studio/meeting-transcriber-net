using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MeetingTranscriber.Audio;

internal static class ProcessLoopback
{
    private const int FirstBuildWithIt = 20348;

    private const string VirtualDevice = "VAD\\Process_Loopback";

    private const int ProcessLoopbackActivation = 1;
    private const int IncludeTargetProcessTree = 0;
    private const int ExcludeTargetProcessTree = 1;
    private const ushort VariantIsBlob = 65;

    private static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");

    internal static bool IsAvailable => OperatingSystem.IsWindowsVersionAtLeast(10, 0, FirstBuildWithIt);

    internal static AudioClient Following(AudioProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        return Obtained((uint)process.Id, IncludeTargetProcessTree, $"the audio of {process}");
    }

    internal static AudioClient EverythingThisMachinePlays() =>
        Obtained((uint)Environment.ProcessId, ExcludeTargetProcessTree, "this machine's audio");

    private static AudioClient Obtained(uint processId, int tree, string what)
    {
        if (!IsAvailable)
        {
            throw new AudioCaptureException(
                $"This Windows is build {Environment.OSVersion.Version.Build}, and capturing "
                + $"{what} needs {FirstBuildWithIt} or later.");
        }

        AudioClient? client = null;
        ExceptionDispatchInfo? refused = null;

        var activating = new Thread(() =>
        {
            try
            {
                client = Activate(processId, tree, what);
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

    private static AudioClient Activate(uint processId, int tree, string what)
    {
        var wanted = new ActivationParameters
        {
            Type = ProcessLoopbackActivation,
            TargetProcessId = processId,
            Mode = tree,
        };

        var parameters = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParameters>());
        var variant = Marshal.AllocHGlobal(Marshal.SizeOf<BlobVariant>());

        try
        {
            Marshal.StructureToPtr(wanted, parameters, fDeleteOld: false);
            Marshal.StructureToPtr(
                new BlobVariant
                {
                    Type = VariantIsBlob,
                    Size = Marshal.SizeOf<ActivationParameters>(),
                    Data = parameters,
                },
                variant,
                fDeleteOld: false);

            var handler = new Activation();
            var wantedInterface = AudioClientId;

            Marshal.ThrowExceptionForHR(
                ActivateAudioInterfaceAsync(VirtualDevice, in wantedInterface, variant, handler, out var attempt));

            if (!handler.Answered(CaptureLoop.StopsWithin))
            {
                throw AudioDeviceWedgedException.NoAnswerFrom(what);
            }

            handler.Dispose();

            try
            {
                attempt.GetActivateResult(out var result, out var activated);
                Marshal.ThrowExceptionForHR(result);

                return new AudioClient((IAudioClient)activated);
            }
            finally
            {
                Marshal.ReleaseComObject(attempt);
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
        in Guid wantedInterface,
        IntPtr activationParameters,
        [MarshalAs(UnmanagedType.Interface)] IActivateAudioInterfaceCompletionHandler handler,
        [MarshalAs(UnmanagedType.Interface)] out IActivateAudioInterfaceAsyncOperation attempt);

    private sealed class Activation : IActivateAudioInterfaceCompletionHandler, IDisposable
    {
        private readonly ManualResetEventSlim over = new(initialState: false);

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation attempt) => over.Set();

        public void Dispose() => over.Dispose();

        internal bool Answered(TimeSpan within) => over.Wait(within);
    }

    [ComImport]
    [Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(
            [MarshalAs(UnmanagedType.Interface)] IActivateAudioInterfaceAsyncOperation attempt);
    }

    [ComImport]
    [Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(
            out int result,
            [MarshalAs(UnmanagedType.IUnknown)] out object activated);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParameters
    {
        public int Type;
        public uint TargetProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlobVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public int Size;
        public IntPtr Data;
    }
}
