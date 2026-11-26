using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Recording;

public sealed record RecorderSource
{
    private RecorderSource(AudioProcess? follow) => Follow = follow;

    public AudioProcess? Follow { get; }

    public static RecorderSource TheWholeMachine { get; } = new((AudioProcess?)null);

    public bool IsTheWholeMachine => Follow is null;

    public static RecorderSource Following(AudioProcess program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return new RecorderSource(program);
    }
}
