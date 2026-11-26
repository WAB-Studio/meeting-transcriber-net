using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Rendering;

public sealed record PendingRendersResult(
    IReadOnlyList<Guid> Rendered,
    IReadOnlyList<string> CouldNotRender);

public static class PendingRenders
{
    public static PendingRendersResult CatchUpOn(DirectoryInfo root, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(clock);

        IReadOnlyList<Guid> owed;
        UtcTimestamp now;

        try
        {
            if (!CorpusDatabase.HoldsACorpus(root))
            {
                return new PendingRendersResult([], []);
            }

            now = UtcTimestamp.From(clock.GetUtcNow());

            using var reading = CorpusDatabase.Open(root);
            owed = Owed(reading);
        }

        catch (Exception unreadable) when (Rerenderer.Absorbable(unreadable))
        {
            return new PendingRendersResult([], [unreadable.Message]);
        }

        var again = Rerenderer.Each(root, owed, now);

        return new PendingRendersResult(
            again.Rendered,
            [.. again.NotRendered.Select(refused => $"{refused.Meeting}: {refused.Why}")]);
    }

    private static IReadOnlyList<Guid> Owed(CorpusDbContext context)
    {
        var responded = Filed(context, ArtifactKind.DeepgramResponse);
        var readable = Filed(context, ArtifactKind.Transcript);
        var lined = Filed(context, ArtifactKind.Utterances);
        var named = StillOnAnOlderName(context);
        var uncorrected = StillWithoutACorrection(context);

        return context.Meetings
            .AsNoTracking()
            .Where(meeting => meeting.LifecycleState == LifecycleState.Active
                && responded.Contains(meeting.Id)
                && (!(readable.Contains(meeting.Id) && lined.Contains(meeting.Id))
                    || named.Contains(meeting.Id)
                    || uncorrected.Contains(meeting.Id)))
            .OrderBy(meeting => meeting.StartedAt)
            .Select(meeting => meeting.Id)
            .ToArray();
    }

    private static Guid[] StillOnAnOlderName(CorpusDbContext context)
    {
        var namedAt = context.SpeakerAssignments
            .AsNoTracking()
            .Join(context.People, row => row.PersonId, person => person.Id,
                (row, person) => new { row.MeetingId, person.UpdatedAt })
            .ToArray()
            .GroupBy(row => row.MeetingId)
            .ToDictionary(group => group.Key, group => group.Max(row => row.UpdatedAt));

        var writtenAt = context.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.Kind == ArtifactKind.Transcript)
            .Select(artifact => new { artifact.MeetingId, artifact.ConfirmedAt })
            .ToArray()
            .GroupBy(row => row.MeetingId)
            .ToDictionary(group => group.Key, group => group.Max(row => row.ConfirmedAt));

        return namedAt
            .Where(named => writtenAt.TryGetValue(named.Key, out var written) && named.Value > written)
            .Select(named => named.Key)
            .ToArray();
    }

    public static IReadOnlyList<Guid> TouchedBy(
        CorpusDbContext context, IReadOnlyCollection<TerminologyCorrection> corrections)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(corrections);

        if (corrections.Count is 0)
        {
            return [];
        }

        var withATranscript = Filed(context, ArtifactKind.Transcript);
        var candidates = context.Meetings
            .AsNoTracking()
            .Where(meeting => meeting.LifecycleState == LifecycleState.Active
                && withATranscript.Contains(meeting.Id))
            .OrderBy(meeting => meeting.StartedAt)
            .ThenBy(meeting => meeting.Id)
            .Select(meeting => new { meeting.Id, meeting.Title, meeting.Context })
            .ToArray();

        return
        [
            .. candidates
                .Where(meeting => Touches(context, meeting.Id, meeting.Title, meeting.Context, corrections))
                .Select(meeting => meeting.Id),
        ];
    }

    private static bool Touches(
        CorpusDbContext context,
        Guid meetingId,
        string? title,
        string? note,
        IReadOnlyCollection<TerminologyCorrection> corrections)
    {
        var ids = corrections.Select(correction => correction.Id).ToHashSet();
        var reaching = MeetingRenderer.CorrectionsReaching(context, meetingId)
            .Where(correction => ids.Contains(correction.Id))
            .ToArray();

        if (reaching.Length is 0)
        {
            return false;
        }

        var turns = context.Utterances
            .AsNoTracking()
            .Where(turn => turn.MeetingId == meetingId)
            .Select(turn => turn.Text)
            .ToArray();

        return reaching.Any(correction =>
            (title is not null && Terminology.Reaches(title, correction))
            || (note is not null && Terminology.Reaches(note, correction))
            || turns.Any(turn => Terminology.Reaches(turn, correction)));
    }

    private static Guid[] StillWithoutACorrection(CorpusDbContext context)
    {
        var made = context.TerminologyCorrections
            .AsNoTracking()
            .ToArray();

        if (made.Length is 0)
        {
            return [];
        }

        var writtenAt = context.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.Kind == ArtifactKind.Transcript)
            .Select(artifact => new { artifact.MeetingId, artifact.ConfirmedAt })
            .ToArray()
            .GroupBy(row => row.MeetingId)
            .ToDictionary(group => group.Key, group => group.Max(row => row.ConfirmedAt));

        var newer = writtenAt
            .Select(written => (
                Meeting: written.Key,
                Corrections: made.Where(correction => correction.CreatedAt > written.Value).ToArray()))
            .Where(row => row.Corrections.Length > 0)
            .ToDictionary(row => row.Meeting, row => row.Corrections);

        if (newer.Count is 0)
        {
            return [];
        }

        var held = context.Meetings
            .AsNoTracking()
            .Where(meeting => meeting.LifecycleState == LifecycleState.Active)
            .OrderBy(meeting => meeting.StartedAt)
            .ThenBy(meeting => meeting.Id)
            .Select(meeting => new { meeting.Id, meeting.Title, meeting.Context })
            .ToArray();

        return
        [
            .. held
                .Where(meeting => newer.TryGetValue(meeting.Id, out var corrections)
                    && Touches(context, meeting.Id, meeting.Title, meeting.Context, corrections))
                .Select(meeting => meeting.Id),
        ];
    }

    private static IQueryable<Guid> Filed(CorpusDbContext context, ArtifactKind kind) => context.Artifacts
        .Where(artifact => artifact.Kind == kind)
        .Select(artifact => artifact.MeetingId);
}
