
namespace MeetingTranscriber.Audio.Capture;

public sealed class ProgramWatch : IDisposable
{
    private volatile FollowedProgram? watching;

    public bool HasExited => watching?.HasExited ?? false;

    public void Watch(CaptureTarget channelZero)
    {
        var next = channelZero is CaptureTarget.Program program
            ? FollowedProgram.Open(program.Process)
            : null;

        var old = watching;
        watching = next;
        old?.Dispose();
    }

    public void Dispose()
    {
        var old = watching;
        watching = null;
        old?.Dispose();
    }
}
