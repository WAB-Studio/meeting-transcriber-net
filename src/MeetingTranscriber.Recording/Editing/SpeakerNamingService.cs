using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Recording.Editing;

public sealed record SpeakersToName(MeetingSpeakers Heard, IReadOnlyDictionary<string, string> Quoted);

public sealed class SpeakerNamingService(TimeProvider clock) : ISpeakerNamingService
{
    public SpeakersToName Read(DirectoryInfo root, Guid meetingId)
    {
        using var context = CorpusDatabase.Open(root);

        var heard = new MeetingSpeakerRepository(context, clock).Of(meetingId);
        var turns = heard.Voices.Voices.Count > 0 ? MeetingRenderer.AsRead(context, meetingId) : [];

        return new SpeakersToName(heard, heard.Voices.Voices.ToDictionary(
            voice => voice.Label,
            voice => turns.FirstOrDefault(turn => turn.Ordinal == voice.Quoted.Ordinal)?.Text ?? voice.Quoted.Text,
            StringComparer.Ordinal));
    }

    public int Save(DirectoryInfo root, Guid meetingId, IReadOnlyList<SpeakerChoice> answers)
    {
        using var context = CorpusDatabase.Open(root);
        using var saving = context.Database.BeginTransaction();

        var changed = new MeetingSpeakerRepository(context, clock).Save(meetingId, answers);

        if (changed > 0)
        {
            var now = UtcTimestamp.From(clock.GetUtcNow());
            Rerenderer.RenderMeeting(context, meetingId, now);
            NodexOutbox.Requeue(context, [meetingId], now);
        }

        saving.Commit();
        return changed;
    }
}
