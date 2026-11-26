using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Artifacts;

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
        var meeting = context.Meetings.First(row => row.Id == meetingId);
        var path = CorpusFiles.PathFor(meetingId, FileName);
        return DurableArtifact.WriteAllText(
            context, meetingId, now, (ArtifactKind.Manifest, path, Serialise(Of(meeting))))[0];
    }

    public static MeetingCard Of(Meeting meeting) =>
        new(meeting.Id, meeting.StartedAt, meeting.SourceProfile, meeting.Language, meeting.Title);

    // A card found beside audio being imported; one that does not read cleanly is no card at all.
    public static MeetingCard? Read(FileInfo file)
    {
        try
        {
            using var stream = file.OpenRead();
            return JsonSerializer.Deserialize<Card>(stream, Readable) is
            {
                Meeting: { } meeting,
                StartedAt: { } startedAt,
                SourceProfile: { } profile,
                Language: { Length: > 0 } language,
            } card
                ? new MeetingCard(
                    Guid.Parse(meeting),
                    UtcTimestamp.Parse(startedAt),
                    WireNames<SourceProfile>.Parse(profile),
                    language,
                    card.Title)
                : null;
        }
        catch (Exception unreadable)
            when (unreadable is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string Serialise(MeetingCard card) => JsonSerializer.Serialize(
        new Card(
            card.MeetingId.ToString(),
            card.StartedAt.ToStorage(),
            WireNames<SourceProfile>.Of(card.Profile),
            card.Language,
            card.Title),
        Readable);

    private sealed record Card(
        [property: JsonPropertyName("meeting")] string? Meeting,
        [property: JsonPropertyName("started_at")] string? StartedAt,
        [property: JsonPropertyName("source_profile")] string? SourceProfile,
        [property: JsonPropertyName("language")] string? Language,
        [property: JsonPropertyName("title")] string? Title);
}
