using System.Text.Encodings.Web;
using System.Text.Json;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Processing.Summaries;

public sealed record MeetingInput(Guid MeetingId, string TranscribedFrom, IReadOnlyList<Turn> Turns)
{
    private static readonly JsonWriterOptions WriteOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public byte[] Bytes()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriteOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("meeting_id", MeetingId.ToString());
            writer.WriteString("transcribed_from", TranscribedFrom);
            writer.WriteStartArray("turns");
            foreach (var turn in Turns)
            {
                writer.WriteStartObject();
                writer.WriteNumber("ordinal", turn.Ordinal);
                writer.WriteNumber("start_ms", turn.Start.Milliseconds);
                writer.WriteNumber("end_ms", turn.End.Milliseconds);
                writer.WriteString("speaker_label", turn.SpeakerLabel);
                writer.WriteString("text", turn.Text);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    public string Hash
    {
        get
        {
            using var stream = new MemoryStream(Bytes());
            return CorpusFiles.Sha256Of(stream);
        }
    }

    public static MeetingInput Prepare(CorpusDbContext context, Guid meetingId)
    {
        ArgumentNullException.ThrowIfNull(context);

        var reading = new MeetingRepository(context, TimeProvider.System);
        var turns = reading.EveryTurn(meetingId);
        if (turns.Count == 0)
        {
            throw new InvalidOperationException(
                $"Meeting {meetingId} has no turns, so there is nothing to summarise yet. It is "
                + "transcribed and rendered first.");
        }

        var transcribedFrom = reading.TranscribedFrom(meetingId)
            ?? throw new InvalidOperationException(
                $"Meeting {meetingId} does not say which response its turns came from, so a "
                + "citation would have nothing to name. Rendering it again records that.");

        return new MeetingInput(meetingId, transcribedFrom, turns);
    }
}
