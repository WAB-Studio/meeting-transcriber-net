using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Templates;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record NodePath(IReadOnlyList<Node> Nodes);

public sealed record PersonAffiliations(
    Person Person,
    IReadOnlyList<(Node Organization, UtcTimestamp? Since)> Belonged);

public sealed record ClassificationTemplate(MeetingTemplate Template, MeetingFiling Fills);

public sealed record MeetingClassification(
    Meeting Meeting,
    MeetingFiling Chosen,
    IReadOnlyList<Node> Tree,
    IReadOnlyList<PersonAffiliations> Everybody,
    Person? Me,
    IReadOnlyList<ClassificationTemplate> Kept,
    IReadOnlyDictionary<(Guid Node, MeetingNodeRole Role), int> NodesUsed,
    IReadOnlyDictionary<Guid, int> PeopleUsed);

public sealed class MeetingClassificationRepository(CorpusDbContext context, TimeProvider clock)
{
    public MeetingClassification Of(Guid meetingId)
    {
        var meeting = context.Meetings.AsNoTracking().First(row => row.Id == meetingId);

        var tree = context.Nodes
            .AsNoTracking()
            .OrderBy(node => node.Name)
            .ToArray();

        var byId = tree.ToDictionary(node => node.Id);

        var links = context.MeetingNodes
            .AsNoTracking()
            .Where(link => link.MeetingId == meetingId)
            .ToArray();

        var named = context.MeetingPeople
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId)
            .ToArray();

        var everybody = Everybody(meeting.StartedAt, byId);

        var chosen = new MeetingFiling(
            null,
            Paths(links.Select(link => (link.NodeId, link.Role)), MeetingNodeRole.WorkOf, byId),
            Paths(links.Select(link => (link.NodeId, link.Role)), MeetingNodeRole.Counterpart, byId),
            Paths(links.Select(link => (link.NodeId, link.Role)), MeetingNodeRole.About, byId),
            Slots(named.Select(row => (row.PersonId, row.Role)), everybody));

        return new MeetingClassification(
            meeting,
            chosen,
            tree,
            everybody,
            new PersonRepository(context, clock).Me(),
            Kept(byId, everybody),
            NodesUsed(),
            PeopleUsed());
    }

    private Dictionary<(Guid Node, MeetingNodeRole Role), int> NodesUsed() => context.MeetingNodes
        .AsNoTracking()
        .ToArray()
        .GroupBy(link => (link.NodeId, link.Role))
        .ToDictionary(group => group.Key, group => group.Select(link => link.MeetingId).Distinct().Count());

    internal Dictionary<Guid, int> PeopleUsed() => context.MeetingPeople
        .AsNoTracking()
        .ToArray()
        .GroupBy(row => row.PersonId)
        .ToDictionary(group => group.Key, group => group.Select(row => row.MeetingId).Distinct().Count());

    private IReadOnlyList<ClassificationTemplate> Kept(
        IReadOnlyDictionary<Guid, Node> byId,
        IReadOnlyList<PersonAffiliations> everybody)
    {
        var templates = context.Templates.AsNoTracking().ToArray();
        var nodes = context.TemplateNodes.AsNoTracking().ToArray().ToLookup(row => row.TemplateId);
        var people = context.TemplatePeople.AsNoTracking().ToArray().ToLookup(row => row.TemplateId);

        return
        [
            .. templates
                .OrderBy(template => template.Name, StringComparer.Ordinal)
                .Select(template =>
                {
                    var links = nodes[template.Id].Select(row => (row.NodeId, row.Role)).ToArray();

                    return new ClassificationTemplate(
                        template,
                        new MeetingFiling(
                            null,
                            Paths(links, MeetingNodeRole.WorkOf, byId),
                            Paths(links, MeetingNodeRole.Counterpart, byId),
                            Paths(links, MeetingNodeRole.About, byId),
                            Slots(people[template.Id].Select(row => (row.PersonId, row.Role)), everybody)));
                }),
        ];
    }

    public IReadOnlyList<(MeetingNodeRole Role, NodePath Path)> Filing(Guid meetingId)
    {
        var links = context.MeetingNodes
            .AsNoTracking()
            .Where(link => link.MeetingId == meetingId)
            .ToArray();

        var byId = context.Nodes.AsNoTracking().ToDictionary(node => node.Id);

        return
        [
            .. links
                .Select(link => (link.Role, Path: PathTo(byId[link.NodeId], byId)))
                .OrderBy(filed => filed.Role)
                .ThenBy(filed => filed.Path.Nodes[^1].Name, StringComparer.Ordinal),
        ];
    }

    public IReadOnlyList<(Guid Node, IReadOnlyList<string> Path)> Places(Guid meetingId)
    {
        var places = new List<(Guid Node, IReadOnlyList<string> Path)>();
        var seen = new HashSet<Guid>();

        foreach (var (_, path) in Filing(meetingId))
        {
            for (var at = 0; at < path.Nodes.Count; at++)
            {
                var node = path.Nodes[at];

                if (seen.Add(node.Id))
                {
                    places.Add((node.Id, [.. path.Nodes.Take(at + 1).Select(step => step.Name)]));
                }
            }
        }

        return places;
    }

    public NodePath PathTo(Guid nodeId)
    {
        var byId = context.Nodes.AsNoTracking().ToDictionary(node => node.Id);
        return PathTo(byId[nodeId], byId);
    }

    public void Save(Guid meetingId, MeetingFiling chosen)
    {
        var links = new MeetingLinkRepository(context, clock);
        using var filing = context.Database.BeginTransaction();

        var wanted = chosen.Links;
        var gone = context.MeetingNodes
            .Where(link => link.MeetingId == meetingId)
            .AsEnumerable()
            .Where(link => !wanted.Contains((link.NodeId, link.Role)))
            .ToArray();
        var nodeIds = wanted.Select(link => link.Node).Concat(gone.Select(link => link.NodeId)).Distinct().ToArray();
        var nodes = context.Nodes.Where(node => nodeIds.Contains(node.Id)).ToDictionary(node => node.Id);

        foreach (var (node, role) in wanted)
        {
            links.Link(meetingId, nodes[node], role);
        }

        foreach (var link in gone)
        {
            links.Unlink(meetingId, nodes[link.NodeId], link.Role);
        }

        var naming = chosen.Named;
        var unnamed = context.MeetingPeople
            .Where(row => row.MeetingId == meetingId)
            .AsEnumerable()
            .Where(row => !naming.Contains((row.PersonId, row.Role)))
            .ToArray();
        var personIds = naming.Select(named => named.Person).Concat(unnamed.Select(row => row.PersonId)).Distinct().ToArray();
        var people = context.People.Where(person => personIds.Contains(person.Id)).ToDictionary(person => person.Id);

        foreach (var (person, role) in naming)
        {
            links.Name(meetingId, people[person], role);
        }

        foreach (var row in unnamed)
        {
            links.Unname(meetingId, people[row.PersonId], row.Role);
        }

        NodexOutbox.Requeue(context, [meetingId], UtcTimestamp.From(clock.GetUtcNow()));
        filing.Commit();
    }

    private static NodePath PathTo(Node deepest, IReadOnlyDictionary<Guid, Node> byId)
    {
        var up = new List<Node>();
        for (Node? node = deepest; node is not null; node = node.ParentId is { } parent ? byId[parent] : null)
        {
            up.Add(node);
        }

        up.Reverse();
        return new NodePath(up);
    }

    private static IReadOnlyList<ChosenPath> Paths(
        IEnumerable<(Guid Node, MeetingNodeRole Role)> links,
        MeetingNodeRole role,
        IReadOnlyDictionary<Guid, Node> byId) =>
    [
        .. links
            .Where(link => link.Role == role)
            .Select(link => PathTo(byId[link.Node], byId))
            .OrderBy(path => path.Nodes[^1].Name, StringComparer.Ordinal)
            .Select(path => new ChosenPath([.. path.Nodes.Select(node => node.Id)])),
    ];

    private static IReadOnlyList<ChosenPerson> Slots(
        IEnumerable<(Guid Person, MeetingPersonRole Role)> named,
        IReadOnlyList<PersonAffiliations> everybody)
    {
        var byName = everybody.ToDictionary(
            found => found.Person.Id,
            found => found.Person.DisplayName);

        return
        [
            .. named
                .GroupBy(row => row.Person)
                .OrderBy(person => byName[person.Key], StringComparer.Ordinal)
                .ThenBy(person => person.Key)
                .Select(person => new ChosenPerson(
                    person.Key,
                    person.Any(row => row.Role is MeetingPersonRole.Attended),
                    person.Any(row => row.Role is MeetingPersonRole.Subject))),
        ];
    }

    private IReadOnlyList<PersonAffiliations> Everybody(
        UtcTimestamp startedAt,
        IReadOnlyDictionary<Guid, Node> byId)
    {
        var affiliations = context.Affiliations
            .AsNoTracking()
            .ToArray()
            .Where(affiliation => affiliation.Held(startedAt))
            .ToLookup(affiliation => affiliation.PersonId);

        return
        [
            .. context.People
                .AsNoTracking()
                .OrderBy(person => person.DisplayName)
                .ToArray()
                .Select(person => new PersonAffiliations(
                    person,
                    [
                        .. affiliations[person.Id]
                            .Select(affiliation => (
                                Organization: byId[affiliation.OrganizationId],
                                Since: affiliation.StartedAt))
                            .OrderBy(at => at.Organization.Name, StringComparer.Ordinal),
                    ])),
        ];
    }
}
