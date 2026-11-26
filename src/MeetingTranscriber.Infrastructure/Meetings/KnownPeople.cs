using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record PeopleAround(IReadOnlyList<PersonCandidate> Known, IReadOnlyList<Guid> Organizations);

public static class KnownPeople
{
    public static PeopleAround Around(CorpusDbContext context, PersonLookupContext over)
    {
        var people = context.People.AsNoTracking().ToList();

        var organizationsOf = context.Affiliations.AsNoTracking()
            .Select(affiliation => new { affiliation.PersonId, affiliation.OrganizationId })
            .ToList()
            .GroupBy(affiliation => affiliation.PersonId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<Guid>)[.. group.Select(affiliation => affiliation.OrganizationId).Distinct()]);

        var appearances = Appearances(context);
        var me = new CorpusEditor(context, TimeProvider.System).Me()?.Id;

        var here = appearances
            .Where(seen => seen.Meeting == over.Meeting)
            .Select(seen => seen.Person)
            .Concat(over.PeopleOnTheDraft)
            .Where(person => person != me)
            .ToHashSet();

        var withSomebodyHere = appearances
            .Where(seen => seen.Meeting != over.Meeting && seen.Person != me)
            .GroupBy(seen => seen.Meeting)
            .SelectMany(meeting =>
            {
                var present = meeting.Select(seen => seen.Person).ToHashSet();
                return present.Where(person => present.Any(other => other != person && here.Contains(other)));
            })
            .ToHashSet();

        return new PeopleAround(
            [
                .. people.Select(person => new PersonCandidate(
                    person,
                    organizationsOf.GetValueOrDefault(person.Id) ?? [],
                    withSomebodyHere.Contains(person.Id))),
            ],
            OrganizationsAbove(context, over));
    }

    private static List<(Guid Meeting, Guid Person)> Appearances(CorpusDbContext context) =>
    [
        .. context.MeetingPeople.AsNoTracking()
            .Select(named => new { named.MeetingId, named.PersonId })
            .ToList()
            .Select(named => (named.MeetingId, named.PersonId)),
        .. context.SpeakerAssignments.AsNoTracking()
            .Select(voice => new { voice.MeetingId, voice.PersonId })
            .ToList()
            .Select(voice => (voice.MeetingId, voice.PersonId)),
    ];

    private static List<Guid> OrganizationsAbove(CorpusDbContext context, PersonLookupContext over)
    {
        var held = context.Nodes.AsNoTracking().Select(node => node.Id).ToHashSet();
        var classifying = new MeetingClassificationRepository(context, TimeProvider.System);

        var filedUnder = context.MeetingNodes.AsNoTracking()
            .Where(link => link.MeetingId == over.Meeting)
            .Select(link => link.NodeId)
            .ToList()
            .Concat(over.NodesOnTheDraft);

        return
        [
            .. filedUnder
                .Where(held.Contains)
                .Select(id => classifying.PathTo(id).Nodes[0])
                .Where(root => root.Kind is NodeKind.Organization)
                .Select(root => root.Id)
                .Distinct(),
        ];
    }
}
