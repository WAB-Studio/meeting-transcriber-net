using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Summaries;

public static class ExtractionIntake
{
    public sealed record ExtractionAttempt(
        Guid JobId,
        string Provider,
        string? ProviderVersion,
        string? Model,
        string PromptVersion,
        string InputHash,
        byte[] Output,
        string? SessionId = null,
        Guid? Corrects = null);

    public sealed record ExtractionReceived(
        Guid RunId, bool Accepted, bool HandedBack, IReadOnlyList<ExtractionRefusal> Refusals);

    public static ExtractionReceived Receive(
        CorpusDbContext context, ExtractionAttempt attempt, UtcTimestamp now, bool mayBeHandedBack = false)
    {
        using var transaction = context.Database.BeginTransaction();

        // A person may have stopped the job while Claude Code was answering: then nothing is filed.
        var job = context.ProcessingJobs.FirstOrDefault(row => row.Id == attempt.JobId);
        if (job is not { Kind: JobKind.Extract, State: JobState.Running })
        {
            throw new InvalidOperationException(
                $"Job {attempt.JobId} is not a summary that has been started, so nothing is filed for it.");
        }

        var meetingId = job.MeetingId;

        var handedBackRefusals = attempt.Corrects is { } correctsRunId
            ? context.ExtractionRefusals
                .Where(row => row.ExtractionRunId == correctsRunId)
                .OrderBy(row => row.Ordinal)
                .Select(row => new ExtractionRefusal(row.Condition, row.Path, row.Statement))
                .ToList()
            : [];

        var prepared = MeetingInput.Prepare(context, meetingId);
        var verdict = ExtractionCheck.Of(attempt.Output, attempt.InputHash, prepared);

        var refusals = attempt.Corrects is null
            ? verdict.Refusals
            : ExtractionCorrection.Judge(handedBackRefusals, verdict.Accepted, verdict.Refusals);
        var accepted = refusals.Count == 0 ? verdict.Accepted : null;

        var runId = Guid.NewGuid();

        using var staged = accepted is not null
            ? StagedArtifact.Stage(
                context,
                meetingId,
                ArtifactKind.Extraction,
                CorpusFiles.PathFor(meetingId, $"extractions/{runId}.json"),
                stream => stream.Write(attempt.Output))
            : null;

        var run = new ExtractionRun
        {
            Id = runId,
            MeetingId = meetingId,
            JobId = job.Id,
            Provider = attempt.Provider,
            ProviderVersion = attempt.ProviderVersion,
            Model = attempt.Model,
            PromptVersion = attempt.PromptVersion,
            SchemaVersion = ExtractionReader.SchemaVersion,
            InputHash = attempt.InputHash,
            RawOutputHash = CorpusFiles.Sha256Of(new MemoryStream(attempt.Output)),
            SessionId = attempt.SessionId,
            CorrectsRunId = attempt.Corrects,
            CreatedAt = now,
        };

        context.ExtractionRuns.Add(run);

        var handedBack = false;

        if (accepted is not null)
        {
            context.Summaries.Add(new Summary
            {
                Id = Guid.NewGuid(),
                MeetingId = meetingId,
                ExtractionRunId = run.Id,
                Abstract = accepted.Abstract,
                Body = accepted.Summary,
                CreatedAt = now,
            });

            AddDecisions(context, meetingId, run.Id, accepted, prepared, now);
            AddActions(context, meetingId, run.Id, accepted, prepared, now);
            AddQuestions(context, meetingId, run.Id, accepted, prepared, now);
            NodexOutbox.Queue(context, meetingId, now);

            job.Succeed(now);

            var filed = staged!.Commit(now);

            run.OutputArtifactId = filed.Id;
            run.AcceptedAt = now;
        }
        else
        {
            for (var ordinal = 0; ordinal < refusals.Count; ordinal++)
            {
                var refusal = refusals[ordinal];
                context.ExtractionRefusals.Add(new ExtractionRunRefusal
                {
                    ExtractionRunId = run.Id,
                    Ordinal = ordinal,
                    Condition = refusal.Condition,
                    Path = refusal.Path,
                    Statement = refusal.Statement,
                });
            }

            var message = RefusedMessage(refusals);
            run.LastError = message;

            var alreadyCorrectedOnce = context.ExtractionRuns
                .Any(row => row.JobId == job.Id && row.CorrectsRunId != null);

            if (mayBeHandedBack && attempt.Corrects is null && !alreadyCorrectedOnce
                && ExtractionCorrection.CanRetry(refusals))
            {
                handedBack = true;
            }
            else
            {
                job.FailPermanently(JobFailure.ExtractionRefused, message, now);
            }
        }

        context.SaveChanges();
        transaction.Commit();

        return new ExtractionReceived(run.Id, accepted is not null, handedBack, refusals);
    }

    private static void AddDecisions(
        CorpusDbContext context,
        Guid meetingId,
        Guid runId,
        ExtractionDocument document,
        MeetingInput prepared,
        UtcTimestamp now)
    {
        for (var index = 0; index < document.Decisions.Count; index++)
        {
            var decision = document.Decisions[index];
            context.Decisions.Add(new Decision
            {
                Id = Guid.NewGuid(),
                MeetingId = meetingId,
                ExtractionRunId = runId,
                Ordinal = index,
                Statement = decision.Statement,
                Evidence = CitationFor(prepared, decision.Evidence!),
                CreatedAt = now,
            });
        }
    }

    private static void AddActions(
        CorpusDbContext context,
        Guid meetingId,
        Guid runId,
        ExtractionDocument document,
        MeetingInput prepared,
        UtcTimestamp now)
    {
        for (var index = 0; index < document.Actions.Count; index++)
        {
            var action = document.Actions[index];
            context.ActionItems.Add(new ActionItem
            {
                Id = Guid.NewGuid(),
                MeetingId = meetingId,
                ExtractionRunId = runId,
                Ordinal = index,
                Statement = action.Statement,
                DueDate = action.DueDate,
                Evidence = CitationFor(prepared, action.Evidence!),
                CreatedAt = now,
            });
        }
    }

    private static void AddQuestions(
        CorpusDbContext context,
        Guid meetingId,
        Guid runId,
        ExtractionDocument document,
        MeetingInput prepared,
        UtcTimestamp now)
    {
        for (var index = 0; index < document.OpenQuestions.Count; index++)
        {
            var question = document.OpenQuestions[index];
            context.OpenQuestions.Add(new OpenQuestion
            {
                Id = Guid.NewGuid(),
                MeetingId = meetingId,
                ExtractionRunId = runId,
                Ordinal = index,
                Question = question.Question,
                Evidence = CitationFor(prepared, question.Evidence!),
                CreatedAt = now,
            });
        }
    }

    private static Citation CitationFor(MeetingInput prepared, ExtractedEvidence evidence)
    {
        var turn = prepared.Turns.First(candidate => candidate.Ordinal == evidence.UtteranceOrdinal);
        return new Citation
        {
            MeetingId = prepared.MeetingId,
            UtteranceOrdinal = evidence.UtteranceOrdinal,
            Start = evidence.Start,
            End = turn.End,
            SpeakerLabel = evidence.SpeakerLabel,
            QuotedText = evidence.QuotedText,
            SourceArtifactSha256 = prepared.TranscribedFrom,
        };
    }

    private static string RefusedMessage(IReadOnlyList<ExtractionRefusal> refusals)
    {
        var first = refusals[0];
        return $"The extraction was refused on {refusals.Count} count(s); the first is "
            + $"{WireNames<ExtractionCondition>.Of(first.Condition)} at {first.Path}.";
    }
}
