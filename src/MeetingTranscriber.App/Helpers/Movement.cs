namespace MeetingTranscriber.App.Helpers;

public enum Move
{
    AnsweringAPress,

    EnteringOrLeaving,

    Travelling,
}

public sealed record Movement(bool ThePlatformAllowsAnimation)
{
    public int Milliseconds(Move move) => ThePlatformAllowsAnimation ? AtFullLength(move) : 0;

    private static int AtFullLength(Move move) => move switch
    {
        Move.AnsweringAPress => 150,
        Move.EnteringOrLeaving => 250,
        Move.Travelling => 300,
        _ => throw new ArgumentOutOfRangeException(nameof(move)),
    };
}
