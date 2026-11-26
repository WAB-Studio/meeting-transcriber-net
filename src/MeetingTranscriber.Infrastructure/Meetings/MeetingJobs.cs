using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record MeetingWithProgress(Meeting Meeting, MeetingProgress Owed)
{
    public bool MayBeTriedAgain => Meeting.LifecycleState is LifecycleState.Active && Owed.IsAwaitingUser;
}

public sealed class MeetingJobs(CorpusDbContext context, TimeProvider clock)
{
    public MeetingJobs(CorpusDbContext context, UtcTimestamp at)
        : this(context, new Frozen(at))
    {
    }

    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public IReadOnlyList<MeetingWithProgress> Listed()
    {
        var mightBeStopped = context.ProcessingJobs
            .Where(MeetingProgress.IsJobAwaitingUser)
            .Select(job => job.MeetingId);

        var meetings = context.Meetings
            .AsNoTracking()
            .Where(meeting => (meeting.LifecycleState == LifecycleState.Active
                    && meeting.ArchivedAt == null)
                || mightBeStopped.Contains(meeting.Id))
            .OrderByDescending(meeting => meeting.StartedAt)

            .ThenBy(meeting => meeting.Id)
            .ToList();

        var wanted = meetings.Select(meeting => meeting.Id).ToArray();
        var files = Files(wanted);
        var jobs = Jobs(wanted);

        return meetings
            .Select(meeting => new MeetingWithProgress(
                meeting,
                MeetingProgress.Of(meeting.Id, files[meeting.Id], jobs[meeting.Id])))
            .Where(listed => (listed.Meeting.LifecycleState is LifecycleState.Active
                    && listed.Meeting.ArchivedAt is null)
                || listed.Owed.IsAwaitingUser)
            .ToList();
    }

    public MeetingProgress On(Guid meetingId)
    {
        if (!context.Meetings.AsNoTracking().Any(meeting => meeting.Id == meetingId))
        {
            throw new MeetingStageException($"This corpus holds no meeting {meetingId}.");
        }

        Guid[] one = [meetingId];
        return MeetingProgress.Of(meetingId, Files(one)[meetingId], Jobs(one)[meetingId]);
    }

    public ProcessingJob Take(Guid meetingId) => Answer(meetingId, decline: false);

    public ProcessingJob? TakeIfOffered(Guid meetingId, JobKind kind)
    {
        using var write = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var owed = On(meetingId);

        if (!owed.CanStart || owed.Next != kind)
        {
            return null;
        }

        var job = Taken(meetingId, kind, Now);
        context.SaveChanges();
        write?.Commit();

        return job;
    }

    public ProcessingJob Decline(Guid meetingId) => Answer(meetingId, decline: true);

    public IReadOnlyList<ProcessingJob> TryAgain(Guid meetingId)
    {
        using var write = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var owed = On(meetingId);
        var meeting = context.Meetings.AsNoTracking().First(row => row.Id == meetingId);

        if (!new MeetingWithProgress(meeting, owed).MayBeTriedAgain)
        {
            var why = meeting.LifecycleState is not LifecycleState.Active
                ? "it is on its way out"
                : "nothing on it is waiting on a person to try again";

            throw new MeetingStageException($"Meeting {meetingId} is {owed.Stage} and {owed.Standing}, and {why}.");
        }

        var jobs = context.ProcessingJobs
            .Where(job => job.MeetingId == meetingId)
            .Where(MeetingProgress.IsJobAwaitingUser)
            .ToList();

        jobs.ForEach(job => job.Requeue());
        context.SaveChanges();
        write?.Commit();

        return jobs;
    }

    public ProcessingJob StopSummary(Guid meetingId)
    {
        using var write = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var owed = On(meetingId);

        var running = context.ProcessingJobs
            .FirstOrDefault(job => job.MeetingId == meetingId
                && job.Kind == JobKind.Extract
                && job.State == JobState.Running);

        var waiting = running is null && owed.CanStop
            ? context.ProcessingJobs
                .Where(job => job.MeetingId == meetingId && job.Kind == JobKind.Extract)
                .AsEnumerable()
                .Where(job => job.State.IsQueued())
                .OrderBy(job => job.CreatedAt)
                .ToList()
            : [];

        var stopped = running ?? waiting.FirstOrDefault()
            ?? throw new MeetingStageException(
                $"Meeting {meetingId} has no summary running, and no second summary waiting to run, so there is nothing to stop.");

        running?.Cancel(Now);
        waiting.ForEach(job => job.Cancel(Now));
        context.SaveChanges();
        write?.Commit();

        return stopped;
    }

    private ProcessingJob Answer(Guid meetingId, bool decline)
    {
        using var write = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var owed = On(meetingId);
        var allowed = decline ? owed.CanDecline : owed.CanStart;

        if (!allowed || owed.Next is not { } kind)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} is {owed.Stage} and {owed.Standing}, which offers nothing to "
                + (decline ? "leave" : "take") + ".");
        }

        var now = Now;
        var job = decline ? Left(meetingId, kind, now) : Taken(meetingId, kind, now);
        context.SaveChanges();
        write?.Commit();

        return job;
    }

    private ProcessingJob Taken(Guid meetingId, JobKind kind, UtcTimestamp now)
    {
        var job = ProcessingJob.Queue(Guid.NewGuid(), meetingId, kind, NextKey(meetingId, kind), now);
        context.ProcessingJobs.Add(job);
        return job;
    }

    private ProcessingJob Left(Guid meetingId, JobKind kind, UtcTimestamp now)
    {
        var mine = context.ProcessingJobs
            .Where(job => job.MeetingId == meetingId && job.Kind == kind)
            .ToList();

        var live = mine.Where(job => !job.State.IsTerminal()).ToList();

        if (live.Count > 0)
        {
            live.ForEach(job => job.Cancel(now));
            return live[0];
        }

        if (mine.Find(job => job.State is JobState.Cancelled) is { } already)
        {
            return already;
        }

        var job = ProcessingJob.Queue(Guid.NewGuid(), meetingId, kind, NextKey(meetingId, kind), now);
        job.Cancel(now);
        context.ProcessingJobs.Add(job);
        return job;
    }

    public void EnsureCanTranscribeAgain(Guid meetingId)
    {
        var owed = On(meetingId);
        var meeting = context.Meetings.AsNoTracking().First(row => row.Id == meetingId);

        if (meeting.LifecycleState is not LifecycleState.Active)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} is on its way out, and nothing is bought for a meeting "
                + "somebody asked to get rid of.");
        }

        var responses = context.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.MeetingId == meetingId && artifact.Kind == ArtifactKind.DeepgramResponse)
            .ToList();

        if (responses.Count == 0)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} has not been transcribed yet, so there is nothing to "
                + "transcribe again. Its first transcription is the press on its row.");
        }

        if (ResponseVersions.Highest(responses).Unplaced is { } unplaced)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} names '{unplaced.RelativePath}' as a response and that "
                + "is not a name in the series, so where another would go cannot be settled.");
        }

        if (owed.IsAwaitingUser)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} has a charge nobody has settled — something on it is "
                + "stopped waiting for a person — and another is not made on top of it. Settle "
                + "that one first.");
        }

        var transcriptions = context.ProcessingJobs
            .AsNoTracking()
            .Where(job => job.MeetingId == meetingId && job.Kind == JobKind.Transcribe)
            .ToList();

        if (transcriptions.Any(job => !job.State.IsTerminal()))
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} already has a transcription queued or under way.");
        }
    }

    public ProcessingJob TranscribeAgain(Guid meetingId)
    {
        using var write = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        EnsureCanTranscribeAgain(meetingId);

        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meetingId, JobKind.Transcribe, NextKey(meetingId, JobKind.Transcribe), Now);
        context.ProcessingJobs.Add(job);
        context.SaveChanges();
        write?.Commit();

        return job;
    }

    public ProcessingJob SummariseAgain(Guid meetingId)
    {
        using var write = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var owed = On(meetingId);
        var meeting = context.Meetings.AsNoTracking().First(row => row.Id == meetingId);

        if (meeting.LifecycleState is not LifecycleState.Active)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} is on its way out, and nothing is bought for a meeting "
                + "somebody asked to get rid of.");
        }

        if (!owed.CanRerun)
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} is {owed.Stage} and {owed.Standing}, which offers no "
                + "other summary to ask for.");
        }

        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meetingId, JobKind.Extract, NextKey(meetingId, JobKind.Extract), Now);
        context.ProcessingJobs.Add(job);
        context.SaveChanges();
        write?.Commit();

        return job;
    }

    private string NextKey(Guid meetingId, JobKind kind)
    {
        var already = context.ProcessingJobs.Count(job => job.MeetingId == meetingId && job.Kind == kind);
        return $"{meetingId}/{already + 1}";
    }

    private ILookup<Guid, ArtifactKind> Files(Guid[] meetings)
    {
        var milestones = MeetingStageExtensions.Milestones.ToArray();

        return context.Artifacts
            .AsNoTracking()
            .Where(artifact => meetings.Contains(artifact.MeetingId) && milestones.Contains(artifact.Kind))
            .Select(artifact => new { artifact.MeetingId, artifact.Kind })
            .ToList()
            .ToLookup(artifact => artifact.MeetingId, artifact => artifact.Kind);
    }

    private ILookup<Guid, ProcessingJob> Jobs(Guid[] meetings) => context.ProcessingJobs
        .AsNoTracking()
        .Where(job => meetings.Contains(job.MeetingId))
        .ToList()
        .ToLookup(job => job.MeetingId);

    private sealed class Frozen(UtcTimestamp at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at.Value;
    }
}
