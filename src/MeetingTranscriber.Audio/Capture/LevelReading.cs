using System.Globalization;

namespace MeetingTranscriber.Audio.Capture;

public readonly record struct LevelReading(float Peak)
{
    public bool IsSilent => Peak <= 0;

    public float Decibels => IsSilent ? float.NegativeInfinity : 20 * MathF.Log10(Peak);

    public override string ToString() => IsSilent
        ? "silent"
        : string.Create(CultureInfo.InvariantCulture, $"{Decibels:0.0} dBFS");
}
