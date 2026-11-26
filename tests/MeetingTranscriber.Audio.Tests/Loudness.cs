namespace MeetingTranscriber.Audio.Tests;

internal static class Loudness
{
    internal const float Loud = 0.5f;

    internal static float Of(short sample) => sample / -(float)short.MinValue;

    internal static bool IsLoud(short sample) => MathF.Abs(Of(sample)) > Loud;
}
