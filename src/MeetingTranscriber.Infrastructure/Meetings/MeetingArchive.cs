using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record NewMeeting(
    Guid Id,
    UtcTimestamp StartedAt,
    Duration Duration,
    SourceProfile Profile,
    string Language,
    string? Title = null,
    string? Context = null);

public sealed record ArrivedOn(
    ArtifactKind Kind,
    string FileName,
    Action<Stream> Contents,
    string Verb,
    string Detail);

public static class MeetingArchive
{
    public static (Artifact Source, Artifact Card) New(
        CorpusDbContext corpus, NewMeeting meeting, ArrivedOn source, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(meeting);
        ArgumentException.ThrowIfNullOrWhiteSpace(meeting.Language);

        return Filed(corpus, meeting.Id, meeting, source, now);
    }

    public static (Artifact Source, Artifact Card) Onto(
        CorpusDbContext corpus, Guid meetingId, ArrivedOn source, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        return Filed(corpus, meetingId, null, source, now);
    }

    private static (Artifact Source, Artifact Card) Filed(
        CorpusDbContext corpus,
        Guid meetingId,
        NewMeeting? arriving,
        ArrivedOn source,
        UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(source);

        ArgumentException.ThrowIfNullOrWhiteSpace(source.Verb);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.FileName);

        using var staged = StagedArtifact.Stage(
            corpus,
            meetingId,
            source.Kind,
            CorpusFiles.PathFor(meetingId, source.FileName),
            source.Contents);

        using var filing = corpus.Database.CurrentTransaction is null
            ? corpus.Database.BeginTransaction()
            : null;

        if (arriving is { } meeting)
        {
            corpus.Meetings.Add(new Meeting
            {
                Id = meeting.Id,
                Title = meeting.Title,
                Context = meeting.Context,
                StartedAt = meeting.StartedAt,
                Duration = meeting.Duration,
                SourceProfile = meeting.Profile,
                Language = meeting.Language,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        corpus.AuditEvents.Add(new AuditEvent
        {
            OccurredAt = now,
            Actor = AuditActor.App,
            Action = source.Verb,
            MeetingId = meetingId,
            Detail = source.Detail,
        });

        corpus.SaveChanges();

        var stored = staged.Commit(now);

        filing?.Commit();

        return (stored, MeetingManifest.Write(corpus, meetingId, now));
    }
}
