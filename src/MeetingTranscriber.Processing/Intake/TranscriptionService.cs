using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;

namespace MeetingTranscriber.Processing.Intake;

public delegate Task<long> TranscriptionSender(
    FileInfo audio, DeepgramRequest asked, Stream response, CancellationToken stopping);

public enum TranscriptionOutcome
{
    Filed = 1,

    AlreadyTranscribed = 2,

    NothingWasCharged = 3,

    MayHaveBeenCharged = 4,
}

public sealed record TranscriptionResult(TranscriptionOutcome Outcome, string? Said, JobFailure? Failure = null);

public static class TranscriptionService
{
    private const string Provider = "deepgram";

    public static string RefusedResponseFileName(Guid run) => $"deepgram.refused.{run:N}.json";

    public static Task<TranscriptionResult> TranscribeAsync(
        DirectoryInfo root,
        Guid jobId,
        TranscriptionSender send,
        TimeProvider clock,
        CancellationToken stopping = default) =>
        TranscribeCoreAsync(root, jobId, again: false, approvedAt: null, send, clock, stopping);

    public static Task<TranscriptionResult> TranscribeAgainAsync(
        DirectoryInfo root,
        Guid jobId,
        UtcTimestamp approvedAt,
        TranscriptionSender send,
        TimeProvider clock,
        CancellationToken stopping = default) =>
        TranscribeCoreAsync(root, jobId, again: true, approvedAt, send, clock, stopping);

    private static async Task<TranscriptionResult> TranscribeCoreAsync(
        DirectoryInfo root,
        Guid jobId,
        bool again,
        UtcTimestamp? approvedAt,
        TranscriptionSender send,
        TimeProvider clock,
        CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(clock);

        Guid meetingId;
        DeepgramRequest asked;
        FileInfo audioFile;
        string audioMissingMessage;
        FileInfo temporary;
        FileStream writing;
        TranscriptionRun run;

        using (var context = CorpusDatabase.Open(root))
        {
            var job = context.ProcessingJobs.FirstOrDefault(row => row.Id == jobId);
            if (job is null || job.Kind != JobKind.Transcribe || job.State != JobState.Running)
            {
                throw new InvalidOperationException(
                    $"Job {jobId} is not a transcription that has been started, so nothing is "
                    + "sent for it.");
            }

            meetingId = job.MeetingId;

            if (!again && context.Artifacts.Any(row =>
                    row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse))
            {
                return new TranscriptionResult(TranscriptionOutcome.AlreadyTranscribed, null);
            }

            var audio = context.Artifacts.FirstOrDefault(row =>
                row.MeetingId == meetingId && row.Kind == ArtifactKind.Audio);

            if (audio is null)
            {
                return new TranscriptionResult(
                    TranscriptionOutcome.NothingWasCharged,
                    $"Meeting {meetingId} has no audio in this corpus, so there was nothing to "
                    + "send. Nothing was sent and nothing was charged.",
                    JobFailure.AudioMissing);
            }

            audioFile = CorpusFiles.Locate(root, audio.RelativePath);
            audioFile.Refresh();

            audioMissingMessage =
                $"The audio this meeting is transcribed from is not at '{audioFile.FullName}'. "
                + "Nothing was sent and nothing was charged.";

            if (!audioFile.Exists)
            {
                return new TranscriptionResult(
                    TranscriptionOutcome.NothingWasCharged, audioMissingMessage, JobFailure.AudioMissing);
            }

            var meeting = context.Meetings.First(row => row.Id == meetingId);
            asked = new DeepgramRequest(meeting.SourceProfile, meeting.Language);

            var next = ResponseVersions.Highest(context.Artifacts
                .Where(row => row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse)
                .ToList()).Next;

            temporary = CorpusFiles.UnfinishedBeside(
                CorpusFiles.Locate(root, CorpusFiles.PathFor(meetingId, ResponseVersions.Named(next))));

            try
            {
                writing = new FileStream(
                    temporary.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
            {
                return new TranscriptionResult(
                    TranscriptionOutcome.NothingWasCharged,
                    $"The response could not be given somewhere to land: {failed.Message} "
                    + "Nothing was sent and nothing was charged.",
                    JobFailure.CorpusRefused);
            }

            run = new TranscriptionRun
            {
                Id = Guid.NewGuid(),
                MeetingId = meetingId,
                JobId = jobId,
                Provider = Provider,
                Model = DeepgramRequest.Model,
                SourceProfile = meeting.SourceProfile,
                Language = meeting.Language,
                AudioSha256 = audio.Sha256,
                BillableConfigHash = asked.BillableConfigHash,
                ApprovedAt = approvedAt,
                CreatedAt = UtcTimestamp.From(clock.GetUtcNow()),
            };

            try
            {
                context.TranscriptionRuns.Add(run);
                context.SaveChanges();
            }

            catch (Exception refused) when (refused is not OutOfMemoryException)
            {
                await writing.DisposeAsync().ConfigureAwait(false);
                TryDelete(temporary);

                return new TranscriptionResult(
                    TranscriptionOutcome.NothingWasCharged,
                    "The transcription could not be written into the corpus before anything was "
                    + $"sent: {refused.Message} Nothing was sent and nothing was charged.",
                    JobFailure.CorpusRefused);
            }
        }

        try
        {
            _ = await send(audioFile, asked, writing, stopping).ConfigureAwait(false);
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            await writing.DisposeAsync().ConfigureAwait(false);
            TryDelete(temporary);

            if (thrown is OperationCanceledException && stopping.IsCancellationRequested)
            {
                throw;
            }

            var (outcome, said, failure) = Answered(thrown, audioFile, audioMissingMessage);
            WriteLastError(root, run.Id, said);
            return new TranscriptionResult(outcome, said, failure);
        }

        using var reading = new FileStream(
            temporary.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        await writing.DisposeAsync().ConfigureAwait(false);
        var hash = CorpusFiles.Sha256Of(reading);
        var now = UtcTimestamp.From(clock.GetUtcNow());

        using var filing = CorpusDatabase.Open(root);
        ReceivedMeeting received;

        try
        {
            received = again
                ? MeetingIntake.ReceiveAgainInto(filing, meetingId, temporary, now)
                : MeetingIntake.ReceiveInto(filing, meetingId, temporary, now);
        }
        catch (Exception unfiled) when (unfiled is not OutOfMemoryException)
        {
            return AfterAFailedFiling(
                root, meetingId, run.Id, hash, temporary, reading, now, unfiled.Message, again);
        }

        try
        {
            var tracked = filing.TranscriptionRuns.First(row => row.Id == run.Id);
            tracked.FinishedAt = now;
            tracked.ResponseArtifactId = received.Response.Id;
            filing.SaveChanges();
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            reading.Dispose();
            TryDelete(temporary);

            var said = WriteRunFinishedAgain(root, run.Id, received.Response.Id, now)
                ? "The response was filed and read; the record of which call bought it needed a "
                  + $"second attempt: {failed.Message}"
                : "The response was filed and read, and the record of which call bought it could "
                  + $"not be written: {failed.Message} Nothing was lost and nothing is sent again.";

            return new TranscriptionResult(TranscriptionOutcome.Filed, said);
        }

        reading.Dispose();
        TryDelete(temporary);

        return new TranscriptionResult(TranscriptionOutcome.Filed, null);
    }

    private static bool WriteRunFinishedAgain(
        DirectoryInfo root, Guid runId, Guid responseId, UtcTimestamp now)
    {
        try
        {
            using var retry = CorpusDatabase.Open(root);
            var run = retry.TranscriptionRuns.FirstOrDefault(row => row.Id == runId);

            if (run is null)
            {
                return false;
            }

            run.FinishedAt = now;
            run.ResponseArtifactId = responseId;
            retry.SaveChanges();
            return true;
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static (TranscriptionOutcome Outcome, string Said, JobFailure? Failure) Answered(
        Exception thrown, FileInfo audio, string audioMissingMessage) => thrown switch
        {
            DeepgramKeyException keyless =>
                (TranscriptionOutcome.NothingWasCharged, keyless.Message, JobFailure.NoKeyOnThisMachine),

            FileNotFoundException gone
                when string.Equals(gone.FileName, audio.FullName, StringComparison.Ordinal) =>
                (TranscriptionOutcome.NothingWasCharged, audioMissingMessage, JobFailure.AudioMissing),

            DeepgramCallException failed => failed.WhyNothingWasCharged is { } kind
                ? (TranscriptionOutcome.NothingWasCharged, failed.Message, kind)
                : (TranscriptionOutcome.MayHaveBeenCharged, failed.Message, null),

            _ => (
                TranscriptionOutcome.MayHaveBeenCharged,
                "The call to the provider failed in a way this end cannot read: "
                + $"{thrown.Message} Whether it was charged is not something this end can tell, so "
                + "nothing is sent again on its own.",
                null),
        };

    private static TranscriptionResult AfterAFailedFiling(
        DirectoryInfo root,
        Guid meetingId,
        Guid runId,
        string hash,
        FileInfo temporary,
        FileStream reading,
        UtcTimestamp now,
        string message,
        bool again)
    {
        using var context = CorpusDatabase.Open(root);

        var already = context.Artifacts.FirstOrDefault(row =>
            row.MeetingId == meetingId
            && row.Kind == ArtifactKind.DeepgramResponse
            && row.Sha256 == hash);

        if (already is not null)
        {
            var run = context.TranscriptionRuns.FirstOrDefault(row => row.Id == runId);
            if (run is not null)
            {
                run.FinishedAt = now;
                run.ResponseArtifactId = already.Id;
                context.SaveChanges();
            }

            reading.Dispose();
            TryDelete(temporary);

            var said = again
                ? $"The response was filed as version {ResponseVersions.VersionOf(already)} and "
                  + $"paid for, and what is read out of it was not all written: {message} "
                  + $"'render {meetingId}' writes it again."
                : $"The response was filed and what is read out of it was not: {message} The next "
                  + "launch renders it again.";

            return new TranscriptionResult(TranscriptionOutcome.Filed, said);
        }

        reading.Dispose();

        var kept = CorpusFiles.Locate(root, CorpusFiles.PathFor(meetingId, RefusedResponseFileName(runId)));
        var keptWhere = kept.FullName;
        var setAside = true;

        try
        {
            File.Move(temporary.FullName, kept.FullName, overwrite: false);
        }
        catch (Exception stuck) when (stuck is IOException or UnauthorizedAccessException)
        {
            keptWhere = temporary.FullName;
            setAside = false;
        }

        var unsettled = context.TranscriptionRuns.FirstOrDefault(row => row.Id == runId);
        if (unsettled is not null)
        {
            unsettled.LastError = message;
            context.SaveChanges();
        }

        var saying = $"{message} What the provider sent back was paid for and is kept at '{keptWhere}', "
            + "where nothing files it on its own and check names it until somebody moves or "
            + "deletes it.";

        return new TranscriptionResult(
            TranscriptionOutcome.MayHaveBeenCharged,
            setAside
                ? $"{saying} `import-response \"{keptWhere}\" --corpus \"{root.FullName}\" "
                  + $"--meeting {meetingId} --as-next-version` files it as the next version without "
                  + "sending anything."
                : saying);
    }

    private static void WriteLastError(DirectoryInfo root, Guid runId, string message)
    {
        try
        {
            using var context = CorpusDatabase.Open(root);
            var run = context.TranscriptionRuns.FirstOrDefault(row => row.Id == runId);
            if (run is not null)
            {
                run.LastError = message;
                context.SaveChanges();
            }
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
        }
    }

    private static void TryDelete(FileInfo file)
    {
        try
        {
            File.Delete(file.FullName);
        }
        catch (Exception thrown) when (thrown is IOException or UnauthorizedAccessException)
        {
        }
    }
}
