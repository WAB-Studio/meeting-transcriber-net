using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

// The order results come back in: the meeting's own title first, the word itself next, a look-alike last.
public enum SearchBand
{
    Title = 1,

    Filing = 2,

    Summary = 3,

    Transcript = 4,

    Similar = 5,
}

public sealed record MeetingFound(Meeting Meeting, SearchBand Band);

public static class MeetingSearch
{
    public const int Limit = 50;

    public const int SimilarWordsAsked = 5;

    public const int ShortestPrefix = 3;

    private static readonly string Active = WireNames<LifecycleState>.Of(LifecycleState.Active);

    public static IReadOnlyList<MeetingFound> Find(CorpusDbContext context, string typed)
    {
        var asked = AsTyped(typed);
        if (asked is null)
        {
            return [];
        }

        var running = asked;
        var wrongs = CorpusSearch.WrongSpellingsOf(context, typed);
        if (wrongs.Count > 0)
        {
            running = $"({asked}) OR {string.Join(" OR ", wrongs.Select(CorpusSearch.AsAPhrase))}";
        }

        var best = new Dictionary<Guid, SearchBand>();

        var answers = RawSql.Rows(
            context,
            $"SELECT DISTINCT meeting_id, source FROM ({CorpusSearch.Branches(false)});",
            reader => (Meeting: Guid.Parse(reader.GetString(0)), Source: WireNames<SearchSource>.Parse(reader.GetString(1))),
            command =>
            {
                RawSql.Bind(command, "@query", running);
                RawSql.Bind(command, "@active", Active);
            });

        foreach (var (meeting, source) in answers)
        {
            var band = BandOf(source);
            if (!best.TryGetValue(meeting, out var held) || band < held)
            {
                best[meeting] = band;
            }
        }

        foreach (var meeting in Filed(context, typed))
        {
            if (!best.TryGetValue(meeting, out var held) || SearchBand.Filing < held)
            {
                best[meeting] = SearchBand.Filing;
            }
        }

        foreach (var meeting in SimilarOnly(context, typed))
        {
            best.TryAdd(meeting, SearchBand.Similar);
        }

        var ids = best.Keys.ToList();
        var meetings = context.Meetings.AsNoTracking().Where(meeting => ids.Contains(meeting.Id)).ToList();

        return
        [
            .. meetings
                .Select(meeting => new MeetingFound(meeting, best[meeting.Id]))
                .OrderBy(found => found.Band)
                .ThenByDescending(found => found.Meeting.StartedAt)
                .ThenBy(found => found.Meeting.Id)
                .Take(Limit),
        ];
    }

    public static string? AsTyped(string typed)
    {
        var words = Spellings.WordsOf(typed);
        if (words.Count == 0)
        {
            return null;
        }

        var terms = words.Select(CorpusSearch.AsAPhrase).ToList();
        if (words[^1].Length >= ShortestPrefix)
        {
            terms[^1] += "*";
        }

        return string.Join(' ', terms);
    }

    public static SearchBand BandOf(SearchSource source) => source switch
    {
        SearchSource.Meeting => SearchBand.Title,
        SearchSource.Label or SearchSource.Type => SearchBand.Filing,
        SearchSource.Summary or SearchSource.Decision or SearchSource.Action or SearchSource.Question => SearchBand.Summary,
        SearchSource.Turn or SearchSource.Voice => SearchBand.Transcript,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "No band holds this source."),
    };

    // The index finds one project or one type at a time; this finds what is typed across all of a
    // meeting's projects, their ancestors and its types together, so "demo isolario" finds the demos
    // filed under TechSed › Isolario. Each word typed starts a word of one of those names, as the index
    // matches a prefix, and a short one is the whole word.
    private static IEnumerable<Guid> Filed(CorpusDbContext context, string typed)
    {
        var words = Spellings.WordsOf(typed).Select(Spellings.Folded).ToArray();
        var tree = LabelTree.Read(context);
        var active = context.Meetings.Where(meeting => meeting.LifecycleState == LifecycleState.Active);
        var names = context.MeetingLabels
            .Where(link => active.Any(meeting => meeting.Id == link.MeetingId))
            .Select(link => new { link.MeetingId, link.LabelId })
            .AsEnumerable()
            .SelectMany(link => tree.PathTo(link.LabelId).Names.Select(name => (link.MeetingId, Name: name)))
            .Concat(context.MeetingTypeLinks
                .Where(link => active.Any(meeting => meeting.Id == link.MeetingId))
                .Join(context.MeetingTypes, link => link.MeetingTypeId, type => type.Id, (link, type) => new { link.MeetingId, type.Name })
                .AsEnumerable()
                .Select(link => (link.MeetingId, link.Name)));

        return names
            .GroupBy(one => one.MeetingId, one => one.Name)
            .Where(meeting =>
            {
                var said = meeting.SelectMany(Spellings.WordsOf).Select(Spellings.Folded).ToArray();
                return words.All(word => said.Any(name => word.Length >= ShortestPrefix ? name.StartsWith(word, StringComparison.Ordinal) : name == word));
            })
            .Select(meeting => meeting.Key);
    }

    private static IReadOnlyList<Guid> SimilarOnly(CorpusDbContext context, string typed)
    {
        var words = Spellings.WordsOf(typed);
        if (words.Count != 1)
        {
            return [];
        }

        var folded = Spellings.Folded(words[0]);
        if (folded.Length < MisspelledWords.ShortestWord)
        {
            return [];
        }

        var shortest = (int)Math.Floor(folded.Length * MisspelledWords.CloseEnough);
        var longest = (int)Math.Ceiling(folded.Length / MisspelledWords.CloseEnough);

        var near = RawSql.Rows(
                context,
                "SELECT term FROM utterances_fts_terms WHERE length(term) BETWEEN @shortest AND @longest;",
                reader => reader.GetString(0),
                command =>
                {
                    RawSql.Bind(command, "@shortest", shortest);
                    RawSql.Bind(command, "@longest", longest);
                })
            .Where(term => term != folded)
            .Select(term => (Term: term, Resemblance: Spellings.Resemblance(folded, term)))
            .Where(candidate => candidate.Resemblance >= MisspelledWords.CloseEnough)
            .OrderByDescending(candidate => candidate.Resemblance)
            .ThenBy(candidate => candidate.Term, StringComparer.Ordinal)
            .Take(SimilarWordsAsked)
            .Select(candidate => CorpusSearch.AsAPhrase(candidate.Term))
            .ToList();

        if (near.Count == 0)
        {
            return [];
        }

        return RawSql.Rows(
            context,
            """
            SELECT DISTINCT turn.meeting_id
            FROM utterances_fts
            JOIN utterances AS turn ON turn.rowid = utterances_fts.rowid
            JOIN meetings AS meeting ON meeting.id = turn.meeting_id
            WHERE utterances_fts MATCH @query AND meeting.lifecycle_state = @active;
            """,
            reader => Guid.Parse(reader.GetString(0)),
            command =>
            {
                RawSql.Bind(command, "@query", string.Join(" OR ", near));
                RawSql.Bind(command, "@active", Active);
            });
    }
}
