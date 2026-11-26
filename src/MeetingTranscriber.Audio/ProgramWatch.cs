using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio;

public sealed class ProgramWatch : IDisposable
{
    private volatile FollowedProgram? watching;

    public bool HasGone => watching?.HasGone ?? false;

    public void Watch(CaptureTarget channelZero)
    {
        ArgumentNullException.ThrowIfNull(channelZero);

        if (channelZero.Channel != AudioChannel.Loopback)
        {
            throw new AudioContractException(
                $"Channel 0's watch was handed '{channelZero.Name}', which feeds the "
                + $"{channelZero.Channel} channel and is never a program channel 0 follows.");
        }

        var next = channelZero is CaptureTarget.Program program
            ? FollowedProgram.Watching(program.Process)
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
