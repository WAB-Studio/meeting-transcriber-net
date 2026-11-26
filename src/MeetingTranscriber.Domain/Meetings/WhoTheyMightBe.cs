using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Domain.Meetings;

public sealed record KnownPerson(Person Person, IReadOnlyList<Guid> Organizations, bool MetSomebodyHere);

public sealed record PossiblySame(
    Person Person,
    double Resemblance,
    bool SharesAnOrganization,
    bool MetSomebodyHere);

public sealed record OpenedOver(
    Guid Meeting,
    IReadOnlyCollection<Guid> PeopleOnTheDraft,
    IReadOnlyCollection<Guid> NodesOnTheDraft,
    IReadOnlySet<Guid> NotOffered);

public static class WhoTheyMightBe
{
    public const double Alike = 0.75;

    public const int ShortestPart = 3;

    public const int MostOffered = 3;

    public static IReadOnlyList<PossiblySame> For(
        string typed,
        IEnumerable<KnownPerson> known,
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
                .Select(candidate => new PossiblySame(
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

    // Epsilon so 0.9 computed as 1 - 1/10 lands on its own tenth.
    private static int Tenths(PossiblySame possible) => (int)Math.Floor((possible.Resemblance * 10) + 1e-9);
}
