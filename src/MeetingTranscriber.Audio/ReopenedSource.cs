namespace MeetingTranscriber.Audio;

public static class ReopenedSource
{
    public static bool CarriesTheSequenceOn(CaptureTarget listening)
    {
        ArgumentNullException.ThrowIfNull(listening);

        return Refusing(listening) is null;
    }

    public static void EnsureMayCarryOn(CaptureTarget destination, FramePositions? carryingOn)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (carryingOn is null)
        {
            return;
        }

        if (Refusing(destination) is { } refusal)
        {
            throw new AudioCaptureException(refusal);
        }
    }

    private static string? Refusing(CaptureTarget destination) => destination switch
    {
        CaptureTarget.TheWholeMachine => null,

        CaptureTarget.Program => null,

        CaptureTarget.Endpoint endpoint =>
            $"'{endpoint.Name}' numbers its own frames, so it cannot carry on placing a channel by "
            + "instants the way the device before it was placed: what says where its audio "
            + "belongs is its own counter, and that counter starts again at its own zero. "
            + "What it opens is a stretch of its own.",

        _ => throw new NotSupportedException(
            $"'{destination.Name}' is a way of opening a channel that has not said whether a "
            + "running channel may be carried on to it. Answer it in ReopenedSource."),
    };
}
