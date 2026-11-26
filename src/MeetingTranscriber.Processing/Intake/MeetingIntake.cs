using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Processing.Intake;

public sealed class IntakeException(string message) : Exception(message);

public sealed record MeetingDetails(
    UtcTimestamp StartedAt,
    SourceProfile Profile,
    string Language,
    string? Title = null,
    string? Context = null);

public sealed record ReceivedMeeting(
    Guid MeetingId,
    bool WasAlreadyThere,
    int Turns,
    Artifact Response,
    Artifact Manifest,
    Artifact Transcript,
    Artifact Utterances,
    IReadOnlyList<string> PutBack,
    SpeechPastTheAudio? PastTheAudio);

public sealed record SpeechPastTheAudio(Duration SpeechEnds, Duration Audio);

public sealed record RefusedResponseFiled(ReceivedMeeting Received, Guid RunId, string KeptPath);

public static class MeetingIntake
{
    public static ReceivedMeeting Receive(
        CorpusDbContext context,
        FileInfo response,
        MeetingDetails details,
        UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(details);

        using var bytes = Opened(response);

        var transcript = DeepgramTranscriptParser.Parse(bytes, details.Profile);

        var already = AlreadyFiled(context, bytes);
        var meetingId = already?.MeetingId ?? Guid.NewGuid();

        if (already is not null)
        {
            return Derived(context, meetingId, AlreadyHere(context, already, bytes, meetingId, now), now);
        }

        var (stored, manifest) = MeetingArchive.New(
            context,
            new NewMeeting(
                meetingId,
                details.StartedAt,

                transcript.Audio,
                details.Profile,
                details.Language,
                details.Title,
                details.Context),
            new SourceFile(
                Kind: ArtifactKind.DeepgramResponse,
                FileName: ResponseVersions.First,
                Contents: bytes.CopyTo,
                Verb: "imported",
                Detail: $"the response at '{response.FullName}'"),
            now);

        return Derived(context, meetingId, new Filed(stored, manifest, [], WasAlreadyThere: false), now);
    }

    public static ReceivedMeeting ReceiveInto(
        CorpusDbContext context,
        Guid meetingId,
        FileInfo response,
        UtcTimestamp now) =>
        ReceiveOnto(context, meetingId, response, now, (meeting, bytes) =>
        {
            if (context.Artifacts.FirstOrDefault(artifact =>
                    artifact.MeetingId == meetingId
                    && artifact.Kind == ArtifactKind.DeepgramResponse) is { } filed)
            {
                throw new IntakeException(
                    $"Meeting {meetingId} already has a response and these are not its bytes. A "
                    + "response is paid for once and never written over — "
                    + $"'{filed.RelativePath}' is recorded as {filed.Sha256}. Another response for "
                    + "the same meeting is a new version beside that one, which is what "
                    + "transcribing it again files; this door only ever files a meeting's first.");
            }

            meeting.UpdatedAt = now;

            var (stored, manifest) = MeetingArchive.Onto(
                context,
                meetingId,
                new SourceFile(
                    Kind: ArtifactKind.DeepgramResponse,
                    FileName: ResponseVersions.First,
                    Contents: bytes.CopyTo,

                    Verb: "response filed",
                    Detail: $"the response at '{response.FullName}'"),
                now);

            return Derived(context, meetingId, new Filed(stored, manifest, [], WasAlreadyThere: false), now);
        });

    public static ReceivedMeeting ReceiveAgainInto(
        CorpusDbContext context,
        Guid meetingId,
        FileInfo response,
        UtcTimestamp now) =>
        ReceiveOnto(context, meetingId, response, now, (meeting, bytes) =>
        {
            var series = ResponseVersions.Highest(context.Artifacts
                .Where(artifact => artifact.MeetingId == meetingId
                    && artifact.Kind == ArtifactKind.DeepgramResponse)
                .ToList());

            if (series.Unplaced is { } unplaced)
            {
                throw new IntakeException(
                    $"Meeting {meetingId} names '{unplaced.RelativePath}' as a response and that is "
                    + "not a name in the series, so where another would go cannot be settled. "
                    + $"A response is '{ResponseVersions.First}' or 'deepgram.v<n>.json' from 2 "
                    + "up. Nothing was filed.");
            }

            var next = series.Next;

            meeting.UpdatedAt = now;

            var (stored, manifest) = MeetingArchive.Onto(
                context,
                meetingId,
                new SourceFile(
                    Kind: ArtifactKind.DeepgramResponse,
                    FileName: ResponseVersions.Named(next),
                    Contents: bytes.CopyTo,
                    Verb: next == 1 ? "response filed" : "response filed again",
                    Detail: $"the response at '{response.FullName}', version {next}"),
                now);

            return Derived(context, meetingId, new Filed(stored, manifest, [], WasAlreadyThere: false), now);
        });

    public static RefusedResponseFiled ReceiveWhatWasRefused(
        CorpusDbContext context,
        Guid meetingId,
        FileInfo response,
        UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(response);

        _ = context.Meetings.FirstOrDefault(row => row.Id == meetingId)
            ?? throw new IntakeException(
                $"There is no meeting {meetingId} in this corpus. A response is filed onto a "
                + "meeting that is already here; a response for a meeting nothing knows about "
                + "becomes a meeting of its own instead.");

        string hash;
        using (var opened = Opened(response))
        {
            hash = CorpusFiles.Sha256Of(opened);
        }

        var run = context.TranscriptionRuns
            .Where(row => row.MeetingId == meetingId && row.FinishedAt == null)
            .OrderBy(row => row.CreatedAt)
            .ThenBy(row => row.Id)
            .AsEnumerable()
            .FirstOrDefault(candidate =>
                StillAwaitingAPerson(context, candidate.JobId)
                && KeptBytesMatch(context, meetingId, candidate.Id, hash));

        if (run is null)
        {
            throw new IntakeException(
                $"Meeting {meetingId} has no unfinished transcription whose kept response is these "
                + "bytes, so this is not a response the corpus refused. Only a response one of this "
                + "meeting's own runs paid for and the corpus would not file is filed this way. "
                + "Nothing was filed.");
        }

        var received = ReceiveAgainInto(context, meetingId, response, now);

        run.FinishedAt = now;
        run.ResponseArtifactId = received.Response.Id;

        var job = context.ProcessingJobs.First(row => row.Id == run.JobId);
        job.Succeed(now);

        context.SaveChanges();

        var keptPath = CorpusFiles.PathFor(meetingId, TranscriptionService.RefusedResponseFileName(run.Id));
        return new RefusedResponseFiled(received, run.Id, keptPath);
    }

    private static bool StillAwaitingAPerson(CorpusDbContext context, Guid jobId) =>
        context.ProcessingJobs.FirstOrDefault(row => row.Id == jobId)?.State == JobState.AwaitingUser;

    private static bool KeptBytesMatch(CorpusDbContext context, Guid meetingId, Guid runId, string hash)
    {
        var kept = CorpusFiles.Locate(
            context.Root, CorpusFiles.PathFor(meetingId, TranscriptionService.RefusedResponseFileName(runId)));
        kept.Refresh();

        if (!kept.Exists)
        {
            return false;
        }

        try
        {
            return CorpusFiles.Sha256Of(kept) == hash;
        }
        catch (Exception vanished) when (vanished is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ReceivedMeeting ReceiveOnto(
        CorpusDbContext context,
        Guid meetingId,
        FileInfo response,
        UtcTimestamp now,
        Func<Meeting, Stream, ReceivedMeeting> whenNoRowMatches)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(response);

        using var bytes = Opened(response);

        var meeting = context.Meetings.FirstOrDefault(row => row.Id == meetingId)
            ?? throw new IntakeException(
                $"There is no meeting {meetingId} in this corpus. A response is filed onto a "
                + "meeting that is already here; a response for a meeting nothing knows about "
                + "becomes a meeting of its own instead.");

        if (!context.Artifacts.Any(row =>
                row.MeetingId == meetingId && row.Kind == ArtifactKind.Audio))
        {
            throw new IntakeException(
                $"Meeting {meetingId} has no audio in this corpus, so there is nothing a response "
                + "could be of. A recording that is still running has none until it is stopped, "
                + "and one whose stop never finished has none until recovery completes it — "
                + "'recovery --meeting <id> --keep'.");
        }

        _ = DeepgramTranscriptParser.Parse(bytes, meeting.SourceProfile);

        var already = AlreadyFiled(context, bytes);

        if (already is not null && already.MeetingId != meetingId)
        {
            throw new IntakeException(
                $"These bytes are already meeting {already.MeetingId}'s response, and a response "
                + $"is one meeting's. Filing them onto {meetingId} as well would put one "
                + "conversation under two meetings with nothing afterwards able to tell which is "
                + "which.");
        }

        if (already is not null)
        {
            return Derived(context, meetingId, AlreadyHere(context, already, bytes, meetingId, now), now);
        }

        return whenNoRowMatches(meeting, bytes);
    }

    private sealed record Filed(
        Artifact Stored,
        Artifact Card,
        IReadOnlyList<string> PutBack,
        bool WasAlreadyThere);

    private static FileStream Opened(FileInfo response)
    {
        response.Refresh();
        if (!response.Exists)
        {
            throw new IntakeException($"There is no response at '{response.FullName}'.");
        }

        return response.Open(new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
        });
    }

    private static Artifact? AlreadyFiled(CorpusDbContext context, Stream bytes)
    {
        bytes.Position = 0;
        var sha256 = CorpusFiles.Sha256Of(bytes);
        bytes.Position = 0;

        return context.Artifacts.FirstOrDefault(artifact =>
            artifact.Kind == ArtifactKind.DeepgramResponse && artifact.Sha256 == sha256);
    }

    private static Filed AlreadyHere(
        CorpusDbContext context, Artifact already, Stream bytes, Guid meetingId, UtcTimestamp now)
    {
        var putBack = ArtifactRestore.Restore(context, bytes, now).PutBack;
        return new Filed(already, MeetingManifest.Write(context, meetingId, now), putBack, true);
    }

    private static ReceivedMeeting Derived(
        CorpusDbContext context, Guid meetingId, Filed filed, UtcTimestamp now)
    {
        var rendered = MeetingRenderer.Render(context, meetingId, now);

        return new ReceivedMeeting(
            meetingId,
            filed.WasAlreadyThere,
            rendered.Turns,
            filed.Stored,
            filed.Card,
            rendered.Transcript,
            rendered.Utterances,
            filed.PutBack,
            SpeechPast(context, meetingId));
    }

    private const long AudioToleranceMilliseconds = 1_000;

    private static SpeechPastTheAudio? SpeechPast(CorpusDbContext context, Guid meetingId)
    {
        var audio = context.Meetings.Where(row => row.Id == meetingId).Select(row => row.Duration).Single();
        var turns = context.Utterances.Where(turn => turn.MeetingId == meetingId).Select(turn => turn.End).ToList();

        if (audio is not { } length || turns.Count == 0)
        {
            return null;
        }

        var speechEnds = turns.MaxBy(end => end.Milliseconds);
        return speechEnds.Milliseconds > length.Milliseconds + AudioToleranceMilliseconds
            ? new SpeechPastTheAudio(speechEnds, length)
            : null;
    }
}
