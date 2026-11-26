using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Spool;

public sealed record SpooledSource(AudioChannel Channel, string Heard, string? DeviceId);

public sealed record SpoolCard(
    Guid MeetingId,
    Guid CaptureRunId,
    UtcTimestamp StartedAt,
    SourceProfile Profile,
    CaptureMode Mode,
    IReadOnlyList<SpooledSource> Sources)
{
    public SpooledSource On(AudioChannel channel) => Sources.First(source => source.Channel == channel);
}

// The card a capture writes once, beside its spools, when the devices open: what was recorded,
// for which meeting and run. After a crash it is what lets the corpus rows be written again, so
// reading it treats every field as untrusted.
public static class SpoolManifest
{
    public const string FileName = RecordingFiles.Manifest;

    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static FileInfo In(DirectoryInfo folder) => new(Path.Combine(folder.FullName, FileName));

    public static void Write(DirectoryInfo folder, SpoolCard card)
    {
        var file = In(folder);
        var written = JsonSerializer.SerializeToUtf8Bytes(Stored(card), Readable);

        FileStream stream;
        try
        {
            stream = new FileStream(file.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }
        catch (IOException taken) when (file.Exists)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' is already there, and what a recording says about itself is "
                + "written once. Record into a folder of its own.", taken);
        }

        try
        {
            using (stream)
            {
                stream.Write(written);
            }
        }
        catch
        {
            BlockSpool.Erase(file);
            throw;
        }
    }

    public static SpoolCard? Find(DirectoryInfo folder)
    {
        var file = In(folder);
        return file.Exists ? Read(file) : null;
    }

    public static SpoolCard Read(FileInfo file)
    {
        Card? card;
        try
        {
            using var stream = file.OpenRead();
            card = JsonSerializer.Deserialize<Card>(stream, Readable);
        }
        catch (JsonException malformed)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' does not read as JSON, so it says nothing about the recording "
                + $"beside it: {malformed.Message}");
        }

        if (card is null)
        {
            throw new AudioCaptureException($"'{file.FullName}' holds nothing, so it names no recording.");
        }

        var profile = Parsed(
            file,
            "source_profile",
            () => SourceProfileExtensions.FromWireName(Required(file, "source_profile", card.SourceProfile)));

        return new SpoolCard(
            Identifier(file, "meeting", card.Meeting),
            Identifier(file, "capture_run", card.CaptureRun),
            Parsed(file, "started_at", () => UtcTimestamp.Parse(Required(file, "started_at", card.StartedAt))),
            profile,
            Parsed(
                file,
                "others_capture_mode",
                () => CaptureModeExtensions.FromWireName(
                    Required(file, "others_capture_mode", card.OthersCaptureMode))),
            Sources(file, card, profile));
    }

    private static SpooledSource[] Sources(FileInfo file, Card card, SourceProfile profile)
    {
        var sources = (card.Sources ?? [])
            .Select(source => new SpooledSource(
                Parsed(
                    file,
                    "channel",
                    () => CapturedAudio.ChannelAt(
                        source.Channel ?? throw new AudioContractException("A source names no channel."))),
                Required(file, "heard", source.Heard),
                source.DeviceId))
            .OrderBy(source => CapturedAudio.IndexOf(source.Channel))
            .ToArray();

        Parsed(file, "sources", () =>
        {
            profile.EnsureChannelCount(sources.Length);
            return sources;
        });

        if (sources.Select(source => source.Channel).Distinct().Count() != sources.Length)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' names one of its channels twice, so it does not say what fed "
                + "the other one.");
        }

        // Channel 0 is a program's audio or the whole machine's, never an endpoint.
        if (Array.Find(sources, source => source.Channel == AudioChannel.Loopback)?.DeviceId is { } device)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' says the {AudioChannel.Loopback} channel was fed by device "
                + $"'{device}', and no device ever feeds it.");
        }

        return sources;
    }

    private static Card Stored(SpoolCard card) => new(
        card.MeetingId.ToString(),
        card.CaptureRunId.ToString(),
        card.StartedAt.ToString(),
        card.Profile.ToWireName(),
        card.Mode.ToWireName(),
        [.. card.Sources.Select(source => new Source(
            CapturedAudio.IndexOf(source.Channel), source.Heard, source.DeviceId))]);

    private static Guid Identifier(FileInfo file, string field, string? value) =>
        Guid.TryParse(Required(file, field, value), out var identifier)
            ? identifier
            : throw new AudioCaptureException(
                $"'{file.FullName}' names '{value}' under '{field}', which is not an id.");

    private static string Required(FileInfo file, string field, string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new AudioCaptureException(
                $"'{file.FullName}' says nothing under '{field}', so it does not identify the "
                + "recording this folder holds.")
            : value;

    private static T Parsed<T>(FileInfo file, string field, Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (Exception rejected) when (rejected is AudioContractException or ArgumentException or FormatException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' has a '{field}' this build cannot read: {rejected.Message}");
        }
    }

    private sealed record Card(
        [property: JsonPropertyName("meeting")] string? Meeting,
        [property: JsonPropertyName("capture_run")] string? CaptureRun,
        [property: JsonPropertyName("started_at")] string? StartedAt,
        [property: JsonPropertyName("source_profile")] string? SourceProfile,
        [property: JsonPropertyName("others_capture_mode")] string? OthersCaptureMode,
        [property: JsonPropertyName("sources")] IReadOnlyList<Source>? Sources);

    private sealed record Source(
        [property: JsonPropertyName("channel")] int? Channel,
        [property: JsonPropertyName("heard")] string? Heard,
        [property: JsonPropertyName("device")] string? DeviceId);
}
