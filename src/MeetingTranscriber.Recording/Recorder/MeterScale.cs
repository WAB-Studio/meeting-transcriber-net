namespace MeetingTranscriber.Recording.Recorder;

// A meter's scale (docs/design.md, the scale): linear in dBFS from -60 to 0, shared by the bar and
// the marks under it so the hot zone starts where the colour changes. -60 rather than true silence
// because speech sits around a twentieth of full scale and would barely move a bar from the floor.
public static class MeterScale
{
    public const float Quietest = -60f;

    public const float Loudest = 0f;

    public const float HotFrom = -12f;

    // What the words say for a level under the floor: a number there (-150 dBFS of noise) means nothing.
    public const string BelowTheFloor = "–";

    public static IReadOnlyList<float> Marks { get; } = [-60f, -40f, -20f, -12f, 0f];

    // Clamped: past full scale is the right end, below the floor (and -infinity) the left end.
    public static double Along(float decibels) =>
        Math.Clamp((decibels - Quietest) / (Loudest - Quietest), 0, 1);

    public static bool IsBelowTheFloor(double decibels) => decibels < Quietest;
}
