using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MeetingTranscriber.Processing.Rendering;

public sealed class RenderException(string message, IReadOnlyList<Guid>? meetings = null) : Exception(message)
{
    public IReadOnlyList<Guid> Meetings { get; } = meetings ?? [];
}

public sealed record RenderedMeeting(int Turns, Artifact Transcript, Artifact Utterances);

public static class MeetingRenderer
{
    public static RenderedMeeting Render(CorpusDbContext context, Guid meetingId, UtcTimestamp now)
    {
        var meeting = context.Meetings.FirstOrDefault(row => row.Id == meetingId)
            ?? throw new RenderException($"There is no meeting {meetingId} to render.");
        var turns = Project(context, meeting, now);
        var header = Header(context, meeting);
        var rendered = TranscriptRenderer.Render(header, turns);

        var written = DurableArtifact.WriteAllText(
            context,
            meeting.Id,
            now,
            (ArtifactKind.Transcript, CorpusFiles.PathFor(meeting.Id, "transcript.md"), rendered.Markdown),
            (ArtifactKind.Utterances, CorpusFiles.PathFor(meeting.Id, "utterances.jsonl"), rendered.Jsonl));

        return new RenderedMeeting(
            turns.Count, Of(written, ArtifactKind.Transcript), Of(written, ArtifactKind.Utterances));
    }

    public static IReadOnlyList<Turn> AsRead(CorpusDbContext context, Guid meetingId) =>
        [.. AsReadMarked(context, meetingId).Select(marked => marked.Turn)];

    public static IReadOnlyList<MarkedTurn> AsReadMarked(CorpusDbContext context, Guid meetingId)
    {
        var meeting = context.Meetings.AsNoTracking().FirstOrDefault(row => row.Id == meetingId)
            ?? throw new MeetingStageException($"This corpus holds no meeting {meetingId}.");
        var header = Header(context, meeting);

        return
        [
            .. context.Utterances
                .AsNoTracking()
                .Where(turn => turn.MeetingId == meetingId)
                .OrderBy(turn => turn.Ordinal)
                .ToList()
                .Select(turn =>
                {
                    var read = Terminology.ApplyMarked(turn.Text, header.Corrections, header.NodeDepths);
                    return new MarkedTurn(
                        new Turn(
                            turn.Ordinal,
                            turn.Start,
                            turn.End,
                            turn.Channel,
                            turn.SpeakerLabel,
                            read.Text,
                            turn.Confidence),
                        read.Marks);
                }),
        ];
    }

    // A summary is kept as it was written; corrections made since are applied when it is read, like the turns.
    public static Func<string, string> Correcting(CorpusDbContext context, Guid meetingId)
    {
        var header = Header(context, context.Meetings.AsNoTracking().First(row => row.Id == meetingId));
        return text => Terminology.Apply(text, header.Corrections, header.NodeDepths);
    }

    private static Artifact Of(IReadOnlyList<Artifact> written, ArtifactKind kind) =>
        written.Single(artifact => artifact.Kind == kind);

    private static Artifact Response(CorpusDbContext context, Meeting meeting)
    {
        var responses = context.Artifacts
            .Where(artifact => artifact.MeetingId == meeting.Id && artifact.Kind == ArtifactKind.DeepgramResponse)
            .ToArray();

        var series = ResponseVersions.Highest(responses);

        if (series.Unplaced is { } unplaced)
        {
            throw new RenderException(
                $"Meeting {meeting.Id} names '{unplaced.RelativePath}' as a response and that is "
                + "not a name in the series, so which response the meeting is read from cannot "
                + $"be settled. A response is '{ResponseVersions.First}' or 'deepgram.v<n>.json' "
                + "from 2 up.");
        }

        return series.Highest
            ?? throw new RenderException(
                $"Meeting {meeting.Id} has no response to render from; nothing derived can be produced without it.");
    }

    private static IReadOnlyList<Turn> Project(CorpusDbContext context, Meeting meeting, UtcTimestamp now)
    {
        var response = Response(context, meeting);
        var file = CorpusFiles.Locate(context.Root, response.RelativePath);
        if (!file.Exists)
        {
            throw new RenderException(
                $"Meeting {meeting.Id} names '{response.RelativePath}' as its response and the file is not there.");
        }

        var transcript = DeepgramTranscriptParser.ParseFile(file.FullName, meeting.SourceProfile);
        var turns = Turns.Group(transcript.Segments);

        var assignments = new SpeakerAssignmentRepository(context, new FrozenClock(now));
        Replace(context, meeting.Id, turns, assignments, response, now);

        assignments.AssignMicrophone(meeting.Id, meeting.SourceProfile, transcript.Segments);

        return turns;
    }

    private const string BeforeTheTurnsGo = "projection";

    private static void Replace(
        CorpusDbContext context,
        Guid meeting,
        IReadOnlyList<Turn> turns,
        SpeakerAssignmentRepository assignments,
        Artifact response,
        UtcTimestamp now)
    {
        // Citations anchor on turn ordinals: a response that no longer reaches a cited one is refused.
        RefuseStrandedClaims(context, meeting, turns);

        using var own = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;
        var enclosing = context.Database.CurrentTransaction!;
        // Turns are deleted and written again inside a savepoint, so a failure leaves the old ones.
        enclosing.CreateSavepoint(BeforeTheTurnsGo);

        try
        {
            Forget(context, meeting);
            context.Utterances.Where(turn => turn.MeetingId == meeting).ExecuteDelete();

            foreach (var turn in turns)
            {
                context.Utterances.Add(new Utterance
                {
                    Id = Guid.NewGuid(),
                    MeetingId = meeting,
                    Ordinal = turn.Ordinal,
                    Start = turn.Start,
                    End = turn.End,
                    Channel = turn.Channel,
                    SpeakerLabel = turn.SpeakerLabel,
                    Text = turn.Text,
                    Confidence = turn.Confidence,
                });
            }

            context.SaveChanges();

            assignments.RemoveUnusedAssignments(meeting);

            var source = context.TurnSources.FirstOrDefault(row => row.MeetingId == meeting);
            if (source is null)
            {
                context.TurnSources.Add(new TurnSource
                {
                    MeetingId = meeting,
                    ResponseArtifactId = response.Id,
                    ProjectedAt = now,
                });
            }
            else
            {
                source.ResponseArtifactId = response.Id;
                source.ProjectedAt = now;
            }

            context.SaveChanges();

            enclosing.ReleaseSavepoint(BeforeTheTurnsGo);
            own?.Commit();
        }
        catch
        {
            Undo(enclosing);
            Forget(context, meeting);
            throw;
        }
    }

    private static void RefuseStrandedClaims(
        CorpusDbContext context, Guid meeting, IReadOnlyList<Turn> turns)
    {
        var arriving = turns.Select(turn => turn.Ordinal).ToHashSet();
        var stranded = Cited(context, meeting)
            .Where(ordinal => !arriving.Contains(ordinal))
            .Distinct()
            .Order()
            .ToArray();

        if (stranded.Length > 0)
        {
            throw new RenderException(
                $"Meeting {meeting} has claims citing turns the response it renders from no longer "
                + $"reaches. It produces {turns.Count} turns and they cite "
                + $"{string.Join(", ", stranded)}, so producing them again would leave those claims "
                + "citing nothing.");
        }
    }

    private static IEnumerable<int> Cited(CorpusDbContext context, Guid meeting) =>
    [
        .. context.Decisions.Where(row => row.MeetingId == meeting)
            .Select(row => row.Evidence.UtteranceOrdinal),
        .. context.ActionItems.Where(row => row.MeetingId == meeting)
            .Select(row => row.Evidence.UtteranceOrdinal),
        .. context.OpenQuestions.Where(row => row.MeetingId == meeting)
            .Select(row => row.Evidence.UtteranceOrdinal),
    ];

    private static void Undo(IDbContextTransaction enclosing)
    {
        try
        {
            enclosing.RollbackToSavepoint(BeforeTheTurnsGo);
            enclosing.ReleaseSavepoint(BeforeTheTurnsGo);
        }
        catch (Exception unrecoverable) when (unrecoverable is not OutOfMemoryException)
        {
        }
    }

    private static void Forget(CorpusDbContext context, Guid meeting)
    {
        foreach (var tracked in context.ChangeTracker.Entries<Utterance>()
            .Where(entry => entry.Entity.MeetingId == meeting)
            .ToArray())
        {
            tracked.State = EntityState.Detached;
        }

        foreach (var tracked in context.ChangeTracker.Entries<TurnSource>()
            .Where(entry => entry.Entity.MeetingId == meeting)
            .ToArray())
        {
            tracked.State = EntityState.Detached;
        }
    }

    private static TranscriptHeader Header(CorpusDbContext context, Meeting meeting)
    {
        var names = context.SpeakerAssignments
            .Where(assignment => assignment.MeetingId == meeting.Id)
            .Join(
                context.People,
                assignment => assignment.PersonId,
                person => person.Id,
                (assignment, person) => new { assignment.SpeakerLabel, person.DisplayName })
            .ToDictionary(pair => pair.SpeakerLabel, pair => pair.DisplayName, StringComparer.Ordinal);

        var corrections = CorrectionsFor(context, meeting.Id);
        var named = corrections.Where(correction => correction.NodeId is not null)
            .Select(correction => correction.NodeId!.Value)
            .Distinct()
            .ToArray();
        var depths = context.Nodes
            .Where(node => named.Contains(node.Id))
            .ToDictionary(node => node.Id, node => node.Depth);

        return new TranscriptHeader(
            meeting.Id,
            meeting.StartedAt,
            meeting.Language,
            meeting.Title,
            meeting.Context,
            names,
            corrections)
        {
            NodeDepths = depths,
        };
    }

    public static IReadOnlyList<TerminologyCorrection> CorrectionsFor(CorpusDbContext context, Guid meetingId)
    {
        var frontier = context.MeetingNodes
            .Where(link => link.MeetingId == meetingId)
            .Select(link => link.NodeId)
            .ToArray();

        var scope = new List<Guid>(frontier);
        for (var level = 0; level < Node.MaxDepth && frontier.Length > 0; level++)
        {
            var below = frontier;
            frontier = context.Nodes
                .Where(node => below.Contains(node.Id) && node.ParentId != null)
                .Select(node => node.ParentId!.Value)
                .Distinct()
                .ToArray();
            scope.AddRange(frontier);
        }

        return
        [
            .. context.TerminologyCorrections.Where(correction =>
                (correction.NodeId == null && correction.MeetingId == null)
                || correction.MeetingId == meetingId
                || (correction.NodeId != null && scope.Contains(correction.NodeId.Value))),
        ];
    }
}
