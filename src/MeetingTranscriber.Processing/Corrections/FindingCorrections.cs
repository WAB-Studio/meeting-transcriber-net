using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Corrections;

public sealed record HeardInTheCorpus(IReadOnlyList<HeardWord> Words, IReadOnlyList<Guid> Unread);

public sealed record UnpromptedWords(IReadOnlyList<SuspectWord> Suspects, IReadOnlyList<Guid> Unread);

public static class FindingCorrections
{
    public static IReadOnlyList<WrittenForm> LikeTyped(CorpusDbContext context, string typed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(typed);

        var turns = context.Utterances
            .AsNoTracking()
            .Where(turn => context.Meetings.Any(meeting =>
                meeting.Id == turn.MeetingId && meeting.LifecycleState == LifecycleState.Active))
            .Select(turn => new { turn.MeetingId, turn.Text })
            .ToList()
            .Select(turn => new TurnText(turn.MeetingId, turn.Text));

        return MisspelledWords.LikeTyped(typed, turns);
    }

    public static HeardInTheCorpus Heard(CorpusDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var heard = new List<WordAsHeard>();
        var unread = new List<Guid>();
        var sources = context.TurnSources
            .AsNoTracking()
            .Where(source => context.Meetings.Any(meeting =>
                meeting.Id == source.MeetingId && meeting.LifecycleState == LifecycleState.Active))
            .OrderBy(source => source.MeetingId)
            .ToList();
        var paths = context.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.Kind == ArtifactKind.DeepgramResponse)
            .ToDictionary(artifact => artifact.Id, artifact => artifact.RelativePath);

        var responses = sources
            .Select(source => (source.MeetingId, Path: paths.GetValueOrDefault(source.ResponseArtifactId)))
            .ToList();

        foreach (var response in responses)
        {
            if (response.Path is not null && Read(context, response.Path) is { } words)
            {
                heard.AddRange(words);
            }
            else
            {
                unread.Add(response.MeetingId);
            }
        }

        return new HeardInTheCorpus(MisspelledWords.Tally(heard), unread);
    }

    public static UnpromptedWords Unprompted(CorpusDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var heard = Heard(context);
        var answered = context.TerminologyCorrections
            .AsNoTracking()
            .Select(correction => correction.WrongText)
            .ToList()
            .Concat(new CorpusSettings(context).CorrectSpellings());

        return new UnpromptedWords(MisspelledWords.Unprompted(heard.Words, answered), heard.Unread);
    }

    public static IReadOnlyList<HeardWord> HeardIn(CorpusDbContext context, Guid meetingId)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.TurnSources
            .AsNoTracking()
            .Where(source => source.MeetingId == meetingId)
            .Join(
                context.Artifacts.AsNoTracking(),
                source => source.ResponseArtifactId,
                artifact => artifact.Id,
                (source, artifact) => artifact.RelativePath)
            .FirstOrDefault();

        return path is not null && Read(context, path) is { } words
            ? MisspelledWords.Tally(words)
            : [];
    }

    public static UnpromptedWords UnpromptedIn(CorpusDbContext context, Guid meetingId)
    {
        ArgumentNullException.ThrowIfNull(context);

        _ = new MeetingRepository(context, TimeProvider.System).Row(meetingId);

        var corpus = Unprompted(context);

        return corpus.Unread.Contains(meetingId)
            ? corpus with { Suspects = [] }
            : corpus with { Suspects = MisspelledWords.HeardIn(corpus.Suspects, HeardIn(context, meetingId)) };
    }

    public static string AsMostOftenWritten(CorpusDbContext context, string word)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(word);

        var wanted = word.ToLowerInvariant();
        var texts = context.Utterances
            .AsNoTracking()
            .Where(turn => context.Meetings.Any(meeting =>
                meeting.Id == turn.MeetingId && meeting.LifecycleState == LifecycleState.Active))
            .Select(turn => turn.Text)
            .ToList();

        return texts
            .SelectMany(Spellings.WordsOf)
            .Where(written => string.Equals(written.ToLowerInvariant(), wanted, StringComparison.Ordinal))
            .GroupBy(written => written, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Key)
            .FirstOrDefault() ?? word;
    }

    private static IReadOnlyList<WordAsHeard>? Read(CorpusDbContext context, string relativePath)
    {
        var file = CorpusFiles.Locate(context.Root, relativePath);
        if (!file.Exists)
        {
            return null;
        }

        try
        {
            return DeepgramTranscriptParser.WordsAsHeardInFile(file.FullName);
        }
        catch (Exception unreadable) when (unreadable is DeepgramResponseException
            or IOException
            or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
