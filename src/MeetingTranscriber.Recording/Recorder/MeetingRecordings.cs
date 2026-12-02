using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording.Recorder;

// A meeting that exists and holds the claim on its spool folder before anything is recorded.
// Whoever holds it either hands the claim to a capture session or disposes it, which gives the
// folder back to the launch sweep.
public sealed class PreparedRecording : IDisposable
{
    private CaptureMark? claim;

    internal PreparedRecording(Guid meetingId, DirectoryInfo spool, CaptureMark claim)
    {
        MeetingId = meetingId;
        Spool = spool;
        this.claim = claim;
    }

    public Guid MeetingId { get; }

    public DirectoryInfo Spool { get; }

    // Exactly one owner of the handle at every instant: after this, Dispose has nothing to release.
    public CaptureMark HandOverClaim()
    {
        var handed = claim!;
        claim = null;
        return handed;
    }

    public void Dispose()
    {
        claim?.Dispose();
        claim = null;
    }
}

// Queued: what stopping actually queued, which is nothing when a finish runs again over a meeting
// that already carries the job.
public sealed record FinishedRecording(
    Guid MeetingId,
    Artifact Audio,
    Duration Length,
    IReadOnlyList<JobKind> Queued);

// Recording a meeting into a corpus, with no device in any step: the join of the audio engine
// (folders and spools) and the corpus (rows and artifacts), neither of which may see the other.
public static class MeetingRecordings
{
    // Row first, then the folder, then the claim. A folder with no row is a recording recovery
    // already offers; a row with no folder is a meeting of nothing the sweep removes. Nothing goes
    // between making the folder and claiming it: the launch sweep is enumerating folders like it.
    public static PreparedRecording Open(CorpusDbContext corpus, string language, UtcTimestamp now)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            StartedAt = now,
            SourceProfile = CapturedAudio.Profile,
            Language = language,
            LifecycleState = LifecycleState.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };

        corpus.Meetings.Add(meeting);
        corpus.SaveChanges();

        var spool = CorpusFiles.SpoolFolderFor(corpus.Root, meeting.Id);
        spool.Create();

        try
        {
            return new PreparedRecording(meeting.Id, spool, CaptureMark.Take(spool));
        }
        catch (AudioCaptureException refused)
        {
            // CaptureMark's own words name a second recording, which this new folder cannot have.
            throw new RecordingException(
                $"The folder '{spool.FullName}' for meeting {meeting.Id} was made by this press and would "
                + $"not be claimed a moment later: {refused.InnerException?.Message ?? refused.Message} "
                + "Most often the start's sweep of the meetings nobody recorded reached the folder in "
                + "that instant. Nothing was recorded, and pressing record again starts a meeting of its own.",
                refused);
        }
    }

    // Built from the card alone, which is what was true when the devices opened; the run id on the
    // card is what lets this row be written again from a folder found after a crash.
    public static CaptureRun Began(CorpusDbContext corpus, SpoolCard card)
    {
        var others = card.On(AudioChannel.Loopback);
        var me = card.On(AudioChannel.Microphone);

        var run = new CaptureRun
        {
            Id = card.CaptureRunId,
            MeetingId = card.MeetingId,
            StartedAt = card.StartedAt,
            OthersProcess = card.Mode is CaptureMode.OneProgram ? others.Heard : null,
            OthersCaptureMode = card.Mode,
            MeDeviceId = me.DeviceId,
            MeDeviceName = me.Heard,

            // What the recording comes out as; each device's own format is in its spool's header.
            SampleRate = CapturedAudio.SampleRate,
            ChannelCount = CapturedAudio.ChannelCount,
            BitsPerSample = CapturedAudio.BitsPerSample,
            Recovered = false,
        };

        corpus.CaptureRuns.Add(run);
        corpus.SaveChanges();

        return run;
    }

    // What stopping does, and what recovering a crash-cut recording does: the spools become the
    // meeting's audio, the length and the audio row land in one commit, what the person settled
    // beforehand is queued, and only then, once the corpus's copy reads back to its hash, is the
    // spool folder removed. It is safe to run again over a meeting it already finished.
    // Not on a UI thread: for a long meeting pouring, verifying and hashing take minutes.
    public static FinishedRecording Finish(
        CorpusDbContext corpus,
        Guid meetingId,
        UtcTimestamp now,
        IProgress<SavingWork>? told = null)
    {
        // The folder is derived from the meeting, never passed beside it: two facts that can
        // disagree would file one meeting's audio as another's.
        var spool = CorpusFiles.SpoolFolderFor(corpus.Root, meetingId);

        // First of all, before even a query (which may wait out busy_timeout): it tells every other
        // window, prompt and launch that these blocks are being saved, and refuses a second finish.
        spool.Refresh();
        using var saving = spool.Exists ? SavingMark.Take(spool) : null;

        var meeting = corpus.Meetings.FirstOrDefault(row => row.Id == meetingId)
            ?? throw new RecordingException(
                $"There is no meeting {meetingId} in this corpus, so there is nothing for a "
                + "recording of it to be finished into.");

        told?.Report(SavingWork.WritingTheMeetingDown);

        var card = SpoolManifest.Find(spool);
        if (card is not null && card.MeetingId != meeting.Id)
        {
            throw new RecordingException(
                $"'{spool.FullName}' holds a recording of meeting {card.MeetingId}, not of "
                + $"{meeting.Id}. A recording says which meeting it is, and that is what decides.");
        }

        // Read before anything is copied, so a changes file that will not read stops the finish untouched.
        var changed = SpoolChanges.Find(spool);

        var made = MeetingAudio.Materialise(spool);
        var path = CorpusFiles.PathFor(meeting.Id, MeetingAudio.FileName);
        var hash = CorpusFiles.Sha256Of(made.File);

        // Three cases: the corpus already has this audio's row (a finish run again), a file is
        // already at the path with no row (a finish cut off after the rename), or neither. An
        // Audio artifact is never rewritten, so the first two must hash to what was just made.
        var filed = corpus.Artifacts.FirstOrDefault(
            row => row.MeetingId == meeting.Id && row.Kind == ArtifactKind.Audio && row.RelativePath == path);
        if (filed is not null && !string.Equals(filed.Sha256, hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new RecordingException(
                $"Meeting {meeting.Id} already has its audio filed, and the recording this finish "
                + "just made does not hash to it. One of the two is not this meeting, and a "
                + "recording is never written over another one.");
        }

        var standing = filed is null ? Standing(corpus, path) : null;
        var standingHash = standing is null ? null : CorpusFiles.Sha256Of(standing);
        if (standing is not null && !string.Equals(standingHash, hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new RecordingException(
                $"'{path}' is already there and is not the recording this finish made. The corpus "
                + $"records nothing at that path, and what is standing there is {standingHash} "
                + $"rather than {hash}. A recording is never written over another one.");
        }

        // Staged (copied, flushed, hashed, read back) outside the transaction: EF begins it
        // IMMEDIATE, so inside it the corpus's only write lock would be held for minutes.
        using var staging = filed is null && standing is null
            ? StagedArtifact.Stage(
                corpus,
                meeting.Id,
                ArtifactKind.Audio,
                path,
                into =>
                {
                    using var recording = made.File.OpenRead();
                    recording.CopyTo(into);
                })
            : null;

        // The length and the audio row are one commit, so no reader ever sees a recorded meeting
        // with no length. A context whose save threw here must not be saved again: rolling back
        // leaves EF's tracker holding the length.
        using var filing = corpus.Database.BeginTransaction();

        meeting.Duration = made.Length;
        meeting.UpdatedAt = now;

        // The run the card names, never the latest: a meeting recorded, recovered and recorded
        // again has several.
        if (Ran(corpus, meeting.Id, card) is { } run)
        {
            run.FinishedAt = now;
        }

        Moved(corpus, meeting.Id, changed);

        var adopted = standing is not null
            ? DurableArtifact.Adopt(corpus, meeting.Id, ArtifactKind.Audio, path, standing.Length, standingHash!, now)
            : null;

        corpus.SaveChanges();

        // Last, because renaming audio.wav into place is the one step here nothing can undo: a
        // rollback after it would leave a file only the adopt path above can reach again.
        var audio = filed ?? adopted ?? staging!.Commit(now);

        // After the audio row, because the meeting is Recorded only once that row exists, and inside
        // the transaction so the job moves with the audio. Transcription spends the user's Deepgram
        // credit, so a stop queues it only when the person settled that beforehand, and never a
        // summary: there is no transcription for one to be made from yet.
        var settled = new CorpusSettings(corpus).WhenARecordingEnds();
        var work = new MeetingJobs(corpus, now);
        List<JobKind> started = [];
        if (settled is PostRecordingAction.Transcribe or PostRecordingAction.TranscribeAndSummarise
            && work.TakeIfOffered(meeting.Id, JobKind.Transcribe) is not null)
        {
            started.Add(JobKind.Transcribe);
        }

        filing.Commit();

        // After the commit: the card is a derivative the corpus writes again from the row, so a
        // refused card costs one file a rebuild replaces rather than rolling the audio row back.
        MeetingManifest.Write(corpus, meeting.Id, now);

        // The spool goes only once the corpus's copy, at the path its row names, reads back to the
        // row's hash; until then it is the only copy this finish can vouch for. Nothing here may
        // fail the finish any more: the meeting is committed.
        string? spoolStays;
        try
        {
            spoolStays = Standing(corpus, audio.RelativePath) is not { } copy
                ? "not on disk"
                : string.Equals(CorpusFiles.Sha256Of(copy), audio.Sha256, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : "not what its row says";
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            spoolStays = unreadable.Message;
        }

        // Let go just before the removal, which a held saving mark would refuse.
        saving?.Dispose();

        if (spoolStays is null)
        {
            try
            {
                UnfinishedRecordings.RemoveFiled(UnfinishedRecordings.At(spool));
            }
            catch (AudioCaptureException)
            {
                // Left for the waiting list and `check` to show; the meeting is already filed.
            }
        }

        return new FinishedRecording(meeting.Id, audio, made.Length, started);
    }

    // Asked of the disk again: a FileInfo answers from when it was made.
    private static FileInfo? Standing(CorpusDbContext corpus, string relativePath)
    {
        var file = CorpusFiles.Locate(corpus.Root, relativePath);
        file.Refresh();
        return file.Exists ? file : null;
    }

    // The run the card names, or the meeting's only run when the card is gone. With no card and
    // several runs nothing is guessed: closing the wrong one is a lie nothing afterwards detects.
    internal static CaptureRun? Ran(CorpusDbContext corpus, Guid meetingId, SpoolCard? card)
    {
        if (card is not null)
        {
            return corpus.CaptureRuns.FirstOrDefault(row => row.Id == card.CaptureRunId);
        }

        var runs = corpus.CaptureRuns.Where(row => row.MeetingId == meetingId).Take(2).ToList();
        return runs.Count == 1 ? runs[0] : null;
    }

    // Adds the channel moves the corpus does not hold yet, never rewriting: a finish run again
    // reads the same append-only file. Keyed by meeting, instant and channel; two lines on one key
    // keep the later, which is what the channel was on afterwards.
    private static void Moved(CorpusDbContext corpus, Guid meetingId, IReadOnlyList<SourceChanged> changed)
    {
        if (changed.Count == 0)
        {
            return;
        }

        var already = corpus.CaptureSourceChanges
            .Where(row => row.MeetingId == meetingId)
            .Select(row => new { row.At, row.Channel })
            .ToHashSet();

        var latest = new Dictionary<(UtcTimestamp At, AudioChannel Channel), SourceChanged>();
        foreach (var change in changed)
        {
            latest[(change.At, change.Channel)] = change;
        }

        foreach (var (key, change) in latest)
        {
            if (!already.Add(new { key.At, key.Channel }))
            {
                continue;
            }

            corpus.CaptureSourceChanges.Add(new CaptureSourceChange
            {
                MeetingId = meetingId,
                At = change.At,
                Channel = change.Channel,
                Heard = change.Heard,
                WasHearing = change.WasHearing,
                DeviceId = change.DeviceId,
                Mode = change.Mode,
            });
        }
    }
}
