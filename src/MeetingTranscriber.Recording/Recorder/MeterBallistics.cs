namespace MeetingTranscriber.Recording.Recorder;

// How a meter's bar falls while nothing louder arrives (docs/design.md, its ballistics): a rate,
// 20 dB per 1.5 s, so a bar 5 dB down falls as fast as one 40 dB down. It rises at once, because
// easing the rise would hide a clip.
public static class MeterBallistics
{
    public const double FallDecibels = 20;

    public const double FallMilliseconds = 1500;

    public static double Fall(double shownDecibels, double readDecibels, double elapsedMilliseconds)
    {
        var fallen = shownDecibels - (FallDecibels * Math.Max(0, elapsedMilliseconds) / FallMilliseconds);

        return Math.Max(Math.Max(readDecibels, fallen), MeterScale.Quietest);
    }
}
