using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record NodePath(IReadOnlyList<Node> Nodes);

public sealed record PersonAsOfTheMeeting(
    Person Person,
    IReadOnlyList<(Node Organization, UtcTimestamp? Since)> Belonged);

public sealed record KeptClassification(MeetingTemplate Template, MeetingFiling Fills);

public sealed record MeetingAsClassified(
    Meeting Meeting,
    MeetingFiling Chosen,
    IReadOnlyList<Node> Tree,
    IReadOnlyList<PersonAsOfTheMeeting> Everybody,
    Person? Me,
    IReadOnlyList<KeptClassification> Kept,
    IReadOnlyDictionary<(Guid Node, MeetingNodeRole Role), int> NodesUsed,
    IReadOnlyDictionary<Guid, int> PeopleUsed);

public sealed class MeetingClassificationRepository(CorpusDbContext context, TimeProvider clock)
{
    public MeetingAsClassified Of(Guid meetingId)
    {
        var meeting = context.Meetings.AsNoTracking().FirstOrDefault(row => row.Id == meetingId)
            ?? throw new MeetingStageException($"This corpus holds no meeting {meetingId}.");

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

        return new MeetingAsClassified(
            meeting,
            chosen,
            tree,
            everybody,
            new HumanLayer(context, clock).Me(),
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

    private IReadOnlyList<KeptClassification> Kept(
        IReadOnlyDictionary<Guid, Node> byId,
        IReadOnlyList<PersonAsOfTheMeeting> everybody)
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

                    return new KeptClassification(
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

        if (links.Length == 0)
        {
            return [];
        }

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

        if (!byId.TryGetValue(nodeId, out var found))
        {
            throw new ClassificationException($"This corpus holds no node {nodeId}.");
        }

        return PathTo(found, byId);
    }

    public void Save(Guid meetingId, MeetingFiling chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        var human = new HumanLayer(context, clock);
        using var filing = context.Database.BeginTransaction();

        if (!context.Meetings.Any(row => row.Id == meetingId))
        {
            throw new MeetingStageException($"This corpus holds no meeting {meetingId}.");
        }

        var wanted = chosen.Links;
        var nodes = NodesHeld([.. wanted.Select(link => link.Node)]);
        var stored = context.MeetingNodes.Where(link => link.MeetingId == meetingId).ToArray();

        foreach (var (node, role) in wanted)
        {
            human.Link(meetingId, nodes[node], role);
        }

        var gone = stored.Where(link => !wanted.Contains((link.NodeId, link.Role))).ToArray();
        var unlinking = NodesBy([.. gone.Select(link => link.NodeId)]);

        foreach (var link in gone.Where(link => unlinking.ContainsKey(link.NodeId)))
        {
            human.Unlink(meetingId, unlinking[link.NodeId], link.Role);
        }

        var naming = chosen.Named;
        var people = PeopleHeld([.. naming.Select(named => named.Person)]);
        var known = context.MeetingPeople.Where(row => row.MeetingId == meetingId).ToArray();

        foreach (var (person, role) in naming)
        {
            human.Name(meetingId, people[person], role);
        }

        var unnamed = known.Where(row => !naming.Contains((row.PersonId, row.Role))).ToArray();
        var taking = PeopleBy([.. unnamed.Select(row => row.PersonId)]);

        foreach (var row in unnamed.Where(row => taking.ContainsKey(row.PersonId)))
        {
            human.Unname(meetingId, taking[row.PersonId], row.Role);
        }

        filing.Commit();
    }

    private Dictionary<Guid, Node> NodesBy(IReadOnlyList<Guid> ids)
    {
        var wanted = ids.Distinct().ToArray();

        return context.Nodes.Where(node => wanted.Contains(node.Id)).ToDictionary(node => node.Id);
    }

    private Dictionary<Guid, Person> PeopleBy(IReadOnlyList<Guid> ids)
    {
        var wanted = ids.Distinct().ToArray();

        return context.People.Where(person => wanted.Contains(person.Id)).ToDictionary(person => person.Id);
    }

    private Dictionary<Guid, Node> NodesHeld(IReadOnlyList<Guid> ids)
    {
        var found = NodesBy(ids);

        Refuse(ids, found.Keys, "node");
        return found;
    }

    private Dictionary<Guid, Person> PeopleHeld(IReadOnlyList<Guid> ids)
    {
        var found = PeopleBy(ids);

        Refuse(ids, found.Keys, "person");
        return found;
    }

    private static void Refuse(IReadOnlyList<Guid> wanted, ICollection<Guid> found, string what)
    {
        foreach (var id in wanted.Where(id => !found.Contains(id)))
        {
            throw new ArgumentException($"This corpus holds no {what} {id}.", nameof(wanted));
        }
    }

    private static NodePath PathTo(Node deepest, IReadOnlyDictionary<Guid, Node> byId)
    {
        var up = new List<Node>();
        var walked = new HashSet<Guid>();
        var node = deepest;

        while (walked.Add(node.Id))
        {
            up.Add(node);

            if (node.ParentId is not { } parent || !byId.TryGetValue(parent, out var above))
            {
                break;
            }

            node = above;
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
        IReadOnlyList<PersonAsOfTheMeeting> everybody)
    {
        var byName = everybody.ToDictionary(
            found => found.Person.Id,
            found => found.Person.DisplayName);

        return
        [
            .. named
                .GroupBy(row => row.Person)
                .OrderBy(person => byName.GetValueOrDefault(person.Key, string.Empty), StringComparer.Ordinal)
                .ThenBy(person => person.Key)
                .Select(person => new ChosenPerson(
                    person.Key,
                    person.Any(row => row.Role is MeetingPersonRole.Attended),
                    person.Any(row => row.Role is MeetingPersonRole.Subject))),
        ];
    }

    private IReadOnlyList<PersonAsOfTheMeeting> Everybody(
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
                .Select(person => new PersonAsOfTheMeeting(
                    person,
                    [
                        .. affiliations[person.Id]
                            .Where(affiliation => byId.ContainsKey(affiliation.OrganizationId))
                            .Select(affiliation => (
                                Organization: byId[affiliation.OrganizationId],
                                Since: affiliation.StartedAt))
                            .OrderBy(at => at.Organization.Name, StringComparer.Ordinal),
                    ])),
        ];
    }
}
