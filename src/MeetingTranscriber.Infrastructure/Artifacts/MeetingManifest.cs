using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public sealed class ManifestException(string message) : Exception(message);

public sealed record MeetingCard(
    Guid MeetingId,
    UtcTimestamp StartedAt,
    SourceProfile Profile,
    string Language,
    string? Title);

public static class MeetingManifest
{
    public const string FileName = "manifest.json";

    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Artifact Write(CorpusDbContext context, Guid meetingId, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(context);

        var meeting = context.Meetings.FirstOrDefault(row => row.Id == meetingId)
            ?? throw new ManifestException(
                $"There is no meeting {meetingId}, so there is nothing to write a recovery card about.");

        return DurableArtifact.WriteText(
            context,
            meetingId,
            ArtifactKind.Manifest,
            CorpusFiles.PathFor(meetingId, FileName),
            now,
            Serialise(Of(meeting)));
    }

    public static MeetingCard Of(Meeting meeting)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        return new MeetingCard(
            meeting.Id,
            meeting.StartedAt,
            meeting.SourceProfile,
            meeting.Language,
            meeting.Title);
    }

    public static MeetingCard Read(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        Card? card;
        try
        {
            using var stream = file.OpenRead();
            card = JsonSerializer.Deserialize<Card>(stream, Readable);
        }
        catch (JsonException malformed)
        {
            throw new ManifestException(
                $"'{file.FullName}' does not read as JSON, so it is not a recovery card: {malformed.Message}");
        }

        if (card is null)
        {
            throw new ManifestException($"'{file.FullName}' holds nothing, so it names no meeting.");
        }

        return new MeetingCard(
            Guid.TryParse(Required(file, "meeting", card.Meeting), out var meetingId)
                ? meetingId
                : throw new ManifestException($"'{file.FullName}' names '{card.Meeting}' as its meeting, which is not an id."),
            Parsed(file, "started_at", () => UtcTimestamp.Parse(Required(file, "started_at", card.StartedAt))),
            Parsed(file, "source_profile", () => WireNames<SourceProfile>.Parse(Required(file, "source_profile", card.SourceProfile))),
            Required(file, "language", card.Language),
            card.Title);
    }

    public static string Serialise(MeetingCard card) => JsonSerializer.Serialize(
        new Card(
            card.MeetingId.ToString(),
            card.StartedAt.ToStorage(),
            WireNames<SourceProfile>.Of(card.Profile),
            card.Language,
            card.Title),
        Readable);

    private static string Required(FileInfo file, string field, string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ManifestException(
                $"'{file.FullName}' says nothing under '{field}', so it does not identify the meeting this folder holds.")
            : value;

    private static T Parsed<T>(FileInfo file, string field, Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (Exception rejected) when (rejected is ArgumentException or InvalidOperationException)
        {
            throw new ManifestException($"'{file.FullName}' has a '{field}' this corpus cannot read: {rejected.Message}");
        }
    }

    private sealed record Card(
        [property: JsonPropertyName("meeting")] string? Meeting,
        [property: JsonPropertyName("started_at")] string? StartedAt,
        [property: JsonPropertyName("source_profile")] string? SourceProfile,
        [property: JsonPropertyName("language")] string? Language,
        [property: JsonPropertyName("title")] string? Title);
}
