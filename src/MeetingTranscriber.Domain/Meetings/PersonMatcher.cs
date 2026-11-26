using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Domain.Meetings;

public sealed record PersonCandidate(Person Person, IReadOnlyList<Guid> Organizations, bool MetSomebodyHere);

public sealed record PersonMatch(
    Person Person,
    double Resemblance,
    bool SharesAnOrganization,
    bool MetSomebodyHere);

public sealed record PersonLookupContext(
    Guid Meeting,
    IReadOnlyCollection<Guid> PeopleOnTheDraft,
    IReadOnlyCollection<Guid> NodesOnTheDraft,
    IReadOnlySet<Guid> NotOffered);

public static class PersonMatcher
{
    public const double Alike = 0.75;

    public const int ShortestPart = 3;

    public const int MostOffered = 3;

    public static IReadOnlyList<PersonMatch> Match(
        string typed,
        IEnumerable<PersonCandidate> known,
        IReadOnlyCollection<Guid> organizations,
        IReadOnlySet<Guid> notOffered)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return [];
        }

        var typedFolded = Spellings.Folded(typed);

        return
        [
            .. known
                .Where(candidate => !notOffered.Contains(candidate.Person.Id))
                .Select(candidate => new PersonMatch(
                    candidate.Person,
                    Spellings.Resemblance(typed, candidate.Person.DisplayName),
                    candidate.Organizations.Any(organizations.Contains),
                    candidate.MetSomebodyHere))
                .Where(possible => possible.Resemblance >= Alike || IsAPartOf(typedFolded, possible.Person))
                .OrderByDescending(possible => possible.Resemblance >= Alike)
                .ThenByDescending(Tenths)
                .ThenByDescending(possible => (possible.SharesAnOrganization ? 1 : 0) + (possible.MetSomebodyHere ? 1 : 0))
                .ThenByDescending(possible => possible.Resemblance)
                .ThenBy(possible => possible.Person.DisplayName, StringComparer.Ordinal)
                .ThenBy(possible => possible.Person.Id)
                .Take(MostOffered),
        ];
    }

    private static bool IsAPartOf(string typedFolded, Person person)
    {
        if (typedFolded.Length < ShortestPart)
        {
            return false;
        }

        return Spellings.Folded(person.DisplayName).StartsWith(typedFolded, StringComparison.Ordinal)
            || Spellings.WordsOf(person.DisplayName)
                .Any(word => Spellings.Folded(word).Equals(typedFolded, StringComparison.Ordinal));
    }

    private static int Tenths(PersonMatch possible) => (int)Math.Floor((possible.Resemblance * 10) + 1e-9);
}
