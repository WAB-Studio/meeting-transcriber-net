using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Recording.Recorder;

public sealed record ChannelReading(
    AudioChannel Channel, string? Capturing, string? WasCapturing, LevelReading Level, UtcTimestamp? StoppedAt)
{
    public bool IsSilent => Level.IsSilent;

    public bool Stopped => StoppedAt is not null;

    public bool Moved => WasCapturing is not null;

    public string? Loudness => IsSilent ? null
        : MeterScale.IsBelowTheFloor(Level.Decibels) ? MeterScale.BelowTheFloor
        : Level.ToString();

    public static ChannelReading Loudest(ChannelReading kept, ChannelReading read) =>
        kept.Level.Peak > read.Level.Peak ? read with { Level = kept.Level } : read;

    public static IReadOnlyList<ChannelReading> ReadFrom(MeetingRecording recording) =>
    [
        .. recording.Sources
            .OrderBy(source => CapturedAudio.IndexOf(source.Channel))
            .Select(source => Of(source.Listening, source.Level(), source.EndedAt, source.OpenedOn)),
    ];

    public static ChannelReading Of(CaptureTarget listening, LevelReading level, UtcTimestamp? stoppedAt, CaptureTarget opened) =>
        new(listening.Channel, Named(listening), Same(listening, opened) ? null : Named(opened), level, stoppedAt);

    private static string? Named(CaptureTarget target) =>
        target is CaptureTarget.WholeMachine ? null : target.Name;

    private static bool Same(CaptureTarget listening, CaptureTarget opened) =>
        (listening, opened) switch
        {
            (CaptureTarget.Microphone now, CaptureTarget.Microphone before) =>
                string.Equals(now.Device.Id, before.Device.Id, StringComparison.OrdinalIgnoreCase),
            _ => listening == opened,
        };
}
