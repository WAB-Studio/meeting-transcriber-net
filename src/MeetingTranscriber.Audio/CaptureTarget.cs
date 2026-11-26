using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio;

public abstract record CaptureTarget
{
    private protected CaptureTarget()
    {
    }

    public static CaptureTarget ForChannelZero(AudioProcess? follow) =>
        follow is null ? new TheWholeMachine() : new Program(follow);

    public abstract string Name { get; }

    public abstract AudioChannel Channel { get; }

    public abstract CaptureMode? Mode { get; }

    internal WasapiStream Open(FramePositions? carryingOn)
    {
        ReopenedSource.EnsureMayCarryOn(this, carryingOn);

        return Opening(carryingOn);
    }

    private protected abstract WasapiStream Opening(FramePositions? carryingOn);

    public sealed record Endpoint(AudioDevice Device) : CaptureTarget
    {
        public override string Name => Device.Name;

        public override CaptureMode? Mode => null;

        public override AudioChannel Channel => AudioChannel.Microphone;

        private protected override WasapiStream Opening(FramePositions? carryingOn) =>
            WasapiStream.On(Device, Channel);
    }

    public sealed record Program(AudioProcess Process) : CaptureTarget
    {
        public override string Name => Process.ToString();

        public override CaptureMode? Mode => CaptureMode.OneProgram;

        public override AudioChannel Channel => AudioChannel.Loopback;

        private protected override WasapiStream Opening(FramePositions? carryingOn) =>
            WasapiStream.Following(Process, carryingOn);
    }

    public sealed record TheWholeMachine : CaptureTarget
    {
        public override string Name => "everything this machine plays";

        public override CaptureMode? Mode => CaptureMode.WholeMachine;

        public override AudioChannel Channel => AudioChannel.Loopback;

        private protected override WasapiStream Opening(FramePositions? carryingOn) =>
            WasapiStream.TheWholeMachine(carryingOn);
    }
}
