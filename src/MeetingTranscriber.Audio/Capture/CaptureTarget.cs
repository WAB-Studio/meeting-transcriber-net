using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Capture;

public abstract record CaptureTarget
{
    private protected CaptureTarget()
    {
    }

    public static CaptureTarget Loopback(AudioProcess? process) =>
        process is null ? new WholeMachine() : new Program(process);

    public abstract string Name { get; }

    public abstract AudioChannel Channel { get; }

    public abstract CaptureMode? Mode { get; }

    internal abstract WasapiStream Open(FramePositions? positions);

    public sealed record Microphone(AudioDevice Device) : CaptureTarget
    {
        public override string Name => Device.Name;

        public override CaptureMode? Mode => null;

        public override AudioChannel Channel => AudioChannel.Microphone;

        internal override WasapiStream Open(FramePositions? positions) => WasapiStream.OpenMicrophone(Device);
    }

    public sealed record Program(AudioProcess Process) : CaptureTarget
    {
        public override string Name => Process.ToString();

        public override CaptureMode? Mode => CaptureMode.OneProgram;

        public override AudioChannel Channel => AudioChannel.Loopback;

        internal override WasapiStream Open(FramePositions? positions) =>
            WasapiStream.OpenProcessLoopback(Process, positions);
    }

    public sealed record WholeMachine : CaptureTarget
    {
        public override string Name => "everything this machine plays";

        public override CaptureMode? Mode => CaptureMode.WholeMachine;

        public override AudioChannel Channel => AudioChannel.Loopback;

        internal override WasapiStream Open(FramePositions? positions) =>
            WasapiStream.OpenSystemLoopback(positions);
    }
}
