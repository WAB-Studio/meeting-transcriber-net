using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Recording.Recorder;

// What channel 0 listens to: one program's process tree, or the whole machine.
public sealed record RecorderSource
{
    private RecorderSource(AudioProcess? follow) => Follow = follow;

    public static RecorderSource TheWholeMachine { get; } = new((AudioProcess?)null);

    public AudioProcess? Follow { get; }

    public bool IsTheWholeMachine => Follow is null;

    public static RecorderSource Following(AudioProcess program) => new(program);
}
