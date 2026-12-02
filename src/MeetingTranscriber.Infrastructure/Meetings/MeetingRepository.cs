using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record MeetingSnapshot(
    Meeting Meeting,
    MeetingProgress Progress,
    MeetingInsights Insights,
    AudioAvailability AudioState,
    FileInfo? Audio,
    ExtractionRefusal? SummaryRefusal,
    IReadOnlyList<SummaryVersion> Summaries);

public sealed class MeetingRepository(CorpusDbContext context, TimeProvider clock)
{
    public const int TurnsEitherSide = 2;

    // Meeting ids also arrive from agents over MCP, so a missing one is a refusal.
    public Meeting Row(Guid meetingId) =>
        context.Meetings.AsNoTracking().FirstOrDefault(row => row.Id == meetingId)
            ?? throw new MeetingStageException($"This corpus holds no meeting {meetingId}.");

    public IReadOnlyList<Turn> EveryTurn(Guid meetingId) =>
        AsTurns(context.Utterances
            .Where(turn => turn.MeetingId == meetingId)
            .OrderBy(turn => turn.Ordinal));

    public MeetingSnapshot Of(Guid meetingId)
    {
        var meeting = Row(meetingId);

        var owed = new MeetingJobs(context, clock).On(meetingId);
        var audio = Audio(meetingId, out var recorded);

        var shown = TheRunThatCounts(meetingId);

        return new MeetingSnapshot(
            meeting,
            owed,
            Left(meetingId, shown),
            recorded,
            audio,
            owed is { Failed: JobFailure.ExtractionRefused } ? RefusalOfTheNewestExtraction(meetingId) : null,
            EverySummaryOf(meetingId, shown));
    }

    public IReadOnlyList<Turn> Around(Guid meetingId, int ordinal)
    {
        var first = Math.Max(0, ordinal - TurnsEitherSide);
        var last = ordinal + TurnsEitherSide;

        return AsTurns(context.Utterances
            .Where(turn => turn.MeetingId == meetingId
                && turn.Ordinal >= first
                && turn.Ordinal <= last)
            .OrderBy(turn => turn.Ordinal));
    }

    public IReadOnlyList<Turn> Between(Guid meetingId, Duration from, Duration to, int limit)
        => AsTurns(context.Utterances
            .Where(turn => turn.MeetingId == meetingId && turn.Start >= from && turn.Start < to)
            .OrderBy(turn => turn.Ordinal)
            .Take(limit));

    public string? TranscribedFrom(Guid meetingId) =>
        context.TurnSources
            .AsNoTracking()
            .Where(source => source.MeetingId == meetingId)
            .Join(
                context.Artifacts.AsNoTracking(),
                source => source.ResponseArtifactId,
                artifact => artifact.Id,
                (source, artifact) => artifact.Sha256)
            .FirstOrDefault();

    private static IReadOnlyList<Turn> AsTurns(IQueryable<Utterance> narrowed) =>
    [
        .. narrowed
            .AsNoTracking()
            .ToList()
            .Select(turn => new Turn(
                turn.Ordinal,
                turn.Start,
                turn.End,
                turn.Channel,
                turn.SpeakerLabel,
                turn.Text,
                turn.Confidence)),
    ];

    public void Name(Guid meetingId, string? title)
    {
        var meeting = context.Meetings.First(row => row.Id == meetingId);
        var named = string.IsNullOrWhiteSpace(title) ? null : title.Trim();

        if (string.Equals(named, meeting.Title, StringComparison.Ordinal))
        {
            return;
        }

        Rename(meeting, named);
    }

    // The manifest carries the title, so the row and the card change together or not at all.
    public void Rename(Meeting meeting, string? title)
    {
        using var edit = context.Database.BeginTransaction();

        var now = UtcTimestamp.From(clock.GetUtcNow());
        meeting.Title = title;
        meeting.UpdatedAt = now;
        context.SaveChanges();

        MeetingManifest.Write(context, meeting.Id, now);
        NodexOutbox.Requeue(context, [meeting.Id], now);

        edit.Commit();
    }

    public bool NameIfUntitled(Guid meetingId, string title)
    {
        var meeting = context.Meetings.First(row => row.Id == meetingId);
        var named = title.Trim();

        if (string.IsNullOrEmpty(named) || meeting.Title is not null)
        {
            return false;
        }

        Rename(meeting, named);
        return true;
    }

    public FileInfo? Audio(Guid meetingId, out AudioAvailability recorded)
    {
        var filed = context.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.MeetingId == meetingId && artifact.Kind == ArtifactKind.Audio)
            .Select(artifact => artifact.RelativePath)
            .FirstOrDefault();

        if (filed is null)
        {
            recorded = context.Meetings.AsNoTracking()
                .Any(row => row.Id == meetingId && row.AudioRemovedAt != null)
                ? AudioAvailability.Removed
                : AudioAvailability.NoneYet;
            return null;
        }

        var file = CorpusFiles.Locate(context.Root, filed);

        if (!file.Exists)
        {
            recorded = AudioAvailability.NotWhereTheCorpusSaysItIs;
            return null;
        }

        recorded = AudioAvailability.Playable;
        return file;
    }

    private MeetingInsights Left(Guid meetingId, Guid? summarised)
    {
        var wrote = Wrote(meetingId, summarised);

        if (summarised is not { } accepted)
        {
            return MeetingInsights.Empty with { Wrote = wrote };
        }

        var summary = context.Summaries
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId && row.ExtractionRunId == accepted)
            .Select(row => new { row.Abstract, row.Body })
            .FirstOrDefault();

        var decisions = context.Decisions
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId && row.ExtractionRunId == accepted)
            .ToList()
            .Select(row => new Insight(
                InsightKind.Decision,
                row.Statement,
                row.Evidence.Start,
                row.Evidence.UtteranceOrdinal,
                row.Evidence.QuotedText,
                row.Evidence.SpeakerLabel));

        var actions = context.ActionItems
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId && row.ExtractionRunId == accepted)
            .ToList()
            .Select(row => new Insight(
                InsightKind.Action,
                row.Statement,
                row.Evidence.Start,
                row.Evidence.UtteranceOrdinal,
                row.Evidence.QuotedText,
                row.Evidence.SpeakerLabel));

        var questions = context.OpenQuestions
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId && row.ExtractionRunId == accepted)
            .ToList()
            .Select(row => new Insight(
                InsightKind.Question,
                row.Question,
                row.Evidence.Start,
                row.Evidence.UtteranceOrdinal,
                row.Evidence.QuotedText,
                row.Evidence.SpeakerLabel));

        return new MeetingInsights(
            summary?.Abstract,
            MeetingInsights.InSpokenOrder([.. decisions, .. actions, .. questions]),
            wrote)
        {
            Body = string.IsNullOrWhiteSpace(summary?.Body) ? null : summary.Body,
        };
    }

    private IReadOnlyList<SummaryVersion> EverySummaryOf(Guid meetingId, Guid? shown) =>
        [.. context.ExtractionRuns
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId && row.AcceptedAt != null)
            .OrderByDescending(row => row.AcceptedAt)
            .ThenByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Select(row => new { row.Id, row.Provider, row.Model, row.AcceptedAt })
            .ToList()
            .Select(row => new SummaryVersion(
                row.Id,
                Named(row.Provider, row.Model),
                row.AcceptedAt!.Value,
                row.Id == shown))];

    public void ShowSummary(Guid meetingId, Guid extractionRunId)
    {
        var now = UtcTimestamp.From(clock.GetUtcNow());
        context.ExtractionRuns.Single(run => run.Id == extractionRunId && run.MeetingId == meetingId).ChosenAt = now;
        context.SaveChanges();
        NodexOutbox.Requeue(context, [meetingId], now);
    }

    public Guid? SummaryShown(Guid meetingId) => TheRunThatCounts(meetingId);

    private InsightAuthors Wrote(Guid meetingId, Guid? summarised)
    {
        var transcription = context.TranscriptionRuns
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId && row.FinishedAt != null)
            .OrderByDescending(row => row.FinishedAt)
            .ThenByDescending(row => row.CreatedAt)
            .Select(row => new { row.Provider, row.Model, row.FinishedAt })
            .FirstOrDefault();

        var extraction = context.ExtractionRuns
            .AsNoTracking()
            .Where(row => row.Id == summarised)
            .Select(row => new { row.Provider, row.Model, row.AcceptedAt })
            .FirstOrDefault();

        return new InsightAuthors(
            transcription is null ? null : Named(transcription.Provider, transcription.Model),
            transcription?.FinishedAt,
            extraction is null ? null : Named(extraction.Provider, extraction.Model),
            extraction?.AcceptedAt);
    }

    private ExtractionRefusal? RefusalOfTheNewestExtraction(Guid meetingId)
    {
        var jobId = context.ProcessingJobs
            .AsNoTracking()
            .Where(job => job.MeetingId == meetingId && job.Kind == JobKind.Extract)
            .OrderByDescending(job => job.CreatedAt)
            .Select(job => (Guid?)job.Id)
            .FirstOrDefault();

        if (jobId is not { } id)
        {
            return null;
        }

        var runs = context.ExtractionRuns
            .AsNoTracking()
            .Where(run => run.JobId == id)
            .Select(run => new { run.Id, run.CorrectsRunId, run.CreatedAt })
            .ToList();

        var run = runs.Find(candidate => candidate.CorrectsRunId is not null)
            ?? runs.OrderByDescending(candidate => candidate.CreatedAt).FirstOrDefault();

        if (run is null)
        {
            return null;
        }

        return context.ExtractionRefusals
            .AsNoTracking()
            .Where(refusal => refusal.ExtractionRunId == run.Id && refusal.Ordinal == 0)
            .Select(refusal => new ExtractionRefusal(refusal.Condition, refusal.Path, refusal.Statement))
            .FirstOrDefault();
    }

    private static readonly string TheAcceptedRunOfThisMeeting =
        $"SELECT {CorpusSearch.TheRunThatCounts("@meeting")} AS run;";

    private Guid? TheRunThatCounts(Guid meetingId) => RawSql.Rows(
            context,
            TheAcceptedRunOfThisMeeting,
            reader => reader.IsDBNull(0) ? (Guid?)null : Guid.Parse(reader.GetString(0)),
            command => RawSql.Bind(command, "@meeting", meetingId))
        .Single();

    private static string Named(string provider, string? model) =>
        string.IsNullOrWhiteSpace(model) ? provider : $"{provider} {model}";
}
