using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class ClassificationStoriesTests
{
    [Fact]
    public void The_thirteen_go_in_and_the_corpus_holds_exactly_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.Write(context);

        context.Meetings.Count().ShouldBe(Stories.All.Count);
        context.Nodes.Count().ShouldBe(Stories.Tree.Count);
        context.MeetingNodes.Count().ShouldBe(Stories.Links.Count);
        context.MeetingPeople.Count().ShouldBe(Stories.Named.Count);

        foreach (var title in Stories.All)
        {
            var expected = Stories.Links
                .Where(link => link.Meeting == title)
                .Select(link => (link.Node, link.Role));
            var stored = context.MeetingNodes
                .Where(link => link.MeetingId == stories.MeetingId(title))
                .ToArray()
                .Select(link => (Node: stories.NodeName(link.NodeId), link.Role));

            stored.ShouldBe(expected, ignoreOrder: true, customMessage: title);
        }
    }

    [Fact]
    public void Every_story_names_the_people_it_names_and_no_others()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.Write(context);

        foreach (var title in Stories.All)
        {
            var expected = Stories.Named
                .Where(named => named.Meeting == title)
                .Select(named => (named.Person, named.Role));
            var stored = context.MeetingPeople
                .Where(named => named.MeetingId == stories.MeetingId(title))
                .ToArray()
                .Select(named => (Person: stories.PersonName(named.PersonId), named.Role));

            stored.ShouldBe(expected, ignoreOrder: true, customMessage: title);
        }
    }

    [Theory]
    [InlineData("Facultad de Ingeniería", Stories.Class)]
    [InlineData("AcmeCo", Stories.Candidate)]
    [InlineData("Python Software Foundation", Stories.Conference)]
    [InlineData("Northwind", Stories.TwoCompanies)]
    [InlineData("Orchard", Stories.Selling, Stories.TwoCompanies, Stories.Support)]
    [InlineData(
        "TechSed",
        Stories.Interviewing,
        Stories.TwoProjects,
        Stories.Selling,
        Stories.Team,
        Stories.Dismissal,
        Stories.OneToOne,
        Stories.Daily,
        Stories.Support)]
    public void Searching_an_organization_finds_the_meetings_under_it(string organization, params string[] expected)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.Write(context);

        stories.Under(context, organization).ShouldBe(expected, ignoreOrder: true);
    }

    [Theory]
    [InlineData("Coati", Stories.TwoProjects, Stories.Team, Stories.Daily)]
    [InlineData("Huemul", Stories.TwoProjects)]
    [InlineData("Soporte", Stories.Support)]
    [InlineData("PyCon 2026", Stories.Conference)]
    [InlineData("Algoritmos II 2026-1", Stories.Class)]
    public void Searching_an_initiative_finds_the_meetings_under_it(string initiative, params string[] expected)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.Write(context);

        stories.Under(context, initiative).ShouldBe(expected, ignoreOrder: true);
    }

    [Theory]
    [InlineData("Vikram", Stories.Interviewing)]
    [InlineData("Sam", Stories.Team)]
    [InlineData("Dana", Stories.Dismissal)]
    [InlineData("Jo", Stories.OneToOne)]
    public void Searching_a_person_finds_the_meetings_they_are_on(string person, params string[] expected)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.Write(context);

        var found = context.MeetingPeople
            .Where(named => named.PersonId == stories.PersonId(person))
            .Select(named => named.MeetingId)
            .Distinct()
            .ToArray()
            .Select(stories.MeetingName);

        found.ShouldBe(expected, ignoreOrder: true);
    }

    [Fact]
    public void A_meeting_classified_as_nothing_is_still_a_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Stories.Write(context);

        var unclassified = context.Meetings
            .Where(meeting => !context.MeetingNodes.Any(link => link.MeetingId == meeting.Id))
            .Select(meeting => meeting.Title)
            .ToArray();

        unclassified.ShouldBe([Stories.Casual]);
    }

    [Fact]
    public void A_person_belongs_to_as_many_organizations_as_they_do()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.Write(context);

        var contractor = context.Affiliations
            .Where(affiliation => affiliation.PersonId == stories.PersonId("Sam"))
            .ToArray()
            .Select(affiliation => stories.NodeName(affiliation.OrganizationId));

        contractor.ShouldBe(["Orchard", "TechSed"], ignoreOrder: true);

        var candidate = context.Affiliations
            .Where(affiliation => affiliation.PersonId == stories.PersonId("Vikram"))
            .ToArray();

        stories.NodeName(candidate.Single(spell => spell.Held(Stories.Interviewed)).OrganizationId)
            .ShouldBe("Northwind");
        stories.NodeName(candidate.Single(spell => spell.Held(Stories.Now)).OrganizationId)
            .ShouldBe("TechSed");
    }
}

internal sealed class Stories
{
    public const string Class = "una clase de la facultad";
    public const string Casual = "una junta casual";
    public const string Candidate = "una entrevista, yo candidato";
    public const string Interviewing = "una entrevista, yo entrevistando";
    public const string TwoProjects = "una reunion sobre dos proyectos";
    public const string Selling = "un vendedor con un cliente";
    public const string Team = "un PM con su equipo";
    public const string Conference = "una conferencia";
    public const string TwoCompanies = "una reunion entre dos empresas";
    public const string Dismissal = "RRHH desvinculando";
    public const string OneToOne = "un 1:1 recurrente";
    public const string Daily = "la daily del equipo";
    public const string Support = "soporte post-venta";

    public const string JobAndDegree = "una reunion de trabajo que toca la tesis";

    public const string BothMyEmployers = "una reunion con el cliente donde tambien trabajo";

    public static readonly UtcTimestamp Interviewed = On(2025, 3, 4);

    public static readonly UtcTimestamp Hired = On(2025, 4, 1);

    public static readonly UtcTimestamp Now = On(2026, 8, 6);

    private readonly Dictionary<string, Node> nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Person> people = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Meeting> meetings = new(StringComparer.Ordinal);

    private Stories()
    {
    }

    public static IReadOnlyList<string> All { get; } =
    [
        Class, Casual, Candidate, Interviewing, TwoProjects, Selling, Team,
        Conference, TwoCompanies, Dismissal, OneToOne, Daily, Support,
    ];

    public static IReadOnlyList<string> Everybody { get; } = ["Renée", "Vikram", "Sam", "Dana", "Jo"];

    public static IReadOnlyList<string> Crossed { get; } = [JobAndDegree, BothMyEmployers];

    public static IReadOnlyList<(string Name, string? Parent, NodeKind Kind)> CrossedTree { get; } =
    [
        ("Maestría en Datos", "Facultad de Ingeniería", NodeKind.Initiative),
    ];

    public static IReadOnlyList<string> CrossedPeople { get; } = ["Noa"];

    public static IReadOnlyList<(string Person, string Organization)> CrossedAffiliations { get; } =
    [
        ("Noa", "TechSed"),
        ("Noa", "Orchard"),
        ("Noa", "Facultad de Ingeniería"),
    ];

    public static IReadOnlyList<(string Meeting, string Node, MeetingNodeRole Role)> CrossedLinks { get; } =
    [
        (JobAndDegree, "Coati", MeetingNodeRole.WorkOf),
        (JobAndDegree, "Maestría en Datos", MeetingNodeRole.About),

        (BothMyEmployers, "Coati", MeetingNodeRole.WorkOf),
        (BothMyEmployers, "Orchard", MeetingNodeRole.Counterpart),
    ];

    public static IReadOnlyList<(string Meeting, string Person, MeetingPersonRole Role)> CrossedNamed { get; } =
    [
        (JobAndDegree, "Noa", MeetingPersonRole.Attended),
        (BothMyEmployers, "Sam", MeetingPersonRole.Attended),
    ];

    public static IReadOnlyList<(string Name, string? Parent, NodeKind Kind)> Tree { get; } =
    [
        ("Facultad de Ingeniería", null, NodeKind.Organization),
        ("TechSed", null, NodeKind.Organization),
        ("AcmeCo", null, NodeKind.Organization),
        ("Orchard", null, NodeKind.Organization),
        ("Northwind", null, NodeKind.Organization),
        ("Python Software Foundation", null, NodeKind.Organization),

        ("Algoritmos II 2026-1", "Facultad de Ingeniería", NodeKind.Initiative),
        ("Coati", "TechSed", NodeKind.Initiative),
        ("Huemul", "TechSed", NodeKind.Initiative),
        ("Ventas", "TechSed", NodeKind.Initiative),
        ("Soporte", "TechSed", NodeKind.Initiative),
        ("PyCon 2026", "Python Software Foundation", NodeKind.Initiative),

        ("ticket #4312", "Soporte", NodeKind.Topic),
    ];

    public static IReadOnlyList<(string Meeting, string Node, MeetingNodeRole Role)> Links { get; } =
    [
        (Class, "Algoritmos II 2026-1", MeetingNodeRole.WorkOf),

        (Candidate, "AcmeCo", MeetingNodeRole.Counterpart),
        (Interviewing, "TechSed", MeetingNodeRole.WorkOf),

        (TwoProjects, "Coati", MeetingNodeRole.WorkOf),
        (TwoProjects, "Huemul", MeetingNodeRole.WorkOf),

        (Selling, "Ventas", MeetingNodeRole.WorkOf),
        (Selling, "Orchard", MeetingNodeRole.Counterpart),
        (Team, "Coati", MeetingNodeRole.WorkOf),

        (Conference, "PyCon 2026", MeetingNodeRole.About),

        (TwoCompanies, "Orchard", MeetingNodeRole.Counterpart),
        (TwoCompanies, "Northwind", MeetingNodeRole.Counterpart),
        (Dismissal, "TechSed", MeetingNodeRole.WorkOf),

        (OneToOne, "TechSed", MeetingNodeRole.WorkOf),
        (Daily, "Coati", MeetingNodeRole.WorkOf),

        (Support, "ticket #4312", MeetingNodeRole.WorkOf),
        (Support, "Orchard", MeetingNodeRole.Counterpart),
    ];

    public static IReadOnlyList<(string Meeting, string Person, MeetingPersonRole Role)> Named { get; } =
    [
        (Interviewing, "Vikram", MeetingPersonRole.Attended),
        (Team, "Sam", MeetingPersonRole.Attended),

        (Dismissal, "Dana", MeetingPersonRole.Subject),

        (OneToOne, "Jo", MeetingPersonRole.Attended),
        (OneToOne, "Jo", MeetingPersonRole.Subject),
    ];

    public static Stories Write(CorpusDbContext context) => Write(context, theFilingToo: true);

    public static Stories WriteWithNothingFiled(CorpusDbContext context) =>
        Write(context, theFilingToo: false);

    public static Stories WriteTheCrossingsToo(CorpusDbContext context) =>
        Write(context, theFilingToo: true, theCrossingsToo: true);

    public Guid MeetingId(string title) => meetings[title].Id;

    public Guid NodeId(string name) => nodes[name].Id;

    public Guid PersonId(string name) => people[name].Id;

    public string MeetingName(Guid id) => meetings.Single(entry => entry.Value.Id == id).Key;

    public string NodeName(Guid id) => nodes.Single(entry => entry.Value.Id == id).Key;

    public string PersonName(Guid id) => people.Single(entry => entry.Value.Id == id).Key;

    public IReadOnlyList<string> Under(CorpusDbContext context, string name)
    {
        var root = nodes[name].Id;
        var found = context.MeetingNodes
            .Join(context.Nodes, link => link.NodeId, node => node.Id, (link, node) => new { link, node })
            .Where(pair => pair.node.Id == root
                || pair.node.ParentId == root
                || context.Nodes.Any(above => above.Id == pair.node.ParentId && above.ParentId == root))
            .Select(pair => pair.link.MeetingId)
            .Distinct()
            .ToArray();

        return [.. found.Select(MeetingName)];
    }

    private static UtcTimestamp On(int year, int month, int day) =>
        UtcTimestamp.From(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));

    private static Stories Write(CorpusDbContext context, bool theFilingToo, bool theCrossingsToo = false)
    {
        var stories = new Stories();
        stories.Build(context, theFilingToo, theCrossingsToo);
        context.SaveChanges();
        return stories;
    }

    private void Build(CorpusDbContext context, bool theFilingToo, bool theCrossingsToo)
    {
        foreach (var (name, parent, kind) in Tree)
        {
            var node = parent is null
                ? Node.Root(Guid.NewGuid(), kind, name, Now)
                : Node.Under(Guid.NewGuid(), nodes[parent], kind, name, Now);
            nodes[name] = node;
            context.Nodes.Add(node);
        }

        if (theCrossingsToo)
        {
            foreach (var (name, parent, kind) in CrossedTree)
            {
                var node = Node.Under(Guid.NewGuid(), nodes[parent!], kind, name, Now);
                nodes[name] = node;
                context.Nodes.Add(node);
            }
        }

        foreach (var name in Everybody)
        {
            Somebody(context, name, isMe: name == "Renée");
        }

        At(context, "Vikram", "Northwind", until: Hired);
        At(context, "Vikram", "TechSed", from: Hired);
        At(context, "Sam", "Orchard");
        At(context, "Sam", "TechSed");
        At(context, "Dana", "TechSed");
        At(context, "Jo", "TechSed");

        if (theCrossingsToo)
        {
            foreach (var name in CrossedPeople)
            {
                Somebody(context, name);
            }

            foreach (var (person, organization) in CrossedAffiliations)
            {
                At(context, person, organization);
            }
        }

        foreach (var title in theCrossingsToo ? All.Concat(Crossed) : All)
        {
            var meeting = new Meeting
            {
                Id = Guid.NewGuid(),
                Title = title,
                StartedAt = Now,
                SourceProfile = SourceProfile.Multichannel,
                Language = "es",
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            meetings[title] = meeting;
            context.Meetings.Add(meeting);
        }

        if (!theFilingToo)
        {
            return;
        }

        foreach (var (meeting, node, role) in theCrossingsToo ? Links.Concat(CrossedLinks) : Links)
        {
            context.MeetingNodes.Add(new MeetingNode
            {
                MeetingId = meetings[meeting].Id,
                NodeId = nodes[node].Id,
                Role = role,
                CreatedAt = Now,
            });
        }

        foreach (var (meeting, person, role) in theCrossingsToo ? Named.Concat(CrossedNamed) : Named)
        {
            context.MeetingPeople.Add(new MeetingPerson
            {
                MeetingId = meetings[meeting].Id,
                PersonId = people[person].Id,
                Role = role,
                CreatedAt = Now,
            });
        }
    }

    private void Somebody(CorpusDbContext context, string name, bool isMe = false)
    {
        var person = new Person
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            IsMe = isMe,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        people[name] = person;
        context.People.Add(person);
    }

    private void At(
        CorpusDbContext context,
        string person,
        string organization,
        UtcTimestamp? from = null,
        UtcTimestamp? until = null) =>
        context.Affiliations.Add(Affiliation.At(
            Guid.NewGuid(), people[person], nodes[organization], Now, from, until));
}

public class CrossedStoriesTests
{
    [Fact]
    public void The_crossings_go_in_beside_the_thirteen_and_nothing_is_invented()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteTheCrossingsToo(context);

        context.Meetings.Count().ShouldBe(Stories.All.Count + Stories.Crossed.Count);
        context.Nodes.Count().ShouldBe(Stories.Tree.Count + Stories.CrossedTree.Count);
        context.MeetingNodes.Count().ShouldBe(Stories.Links.Count + Stories.CrossedLinks.Count);
        context.MeetingPeople.Count().ShouldBe(Stories.Named.Count + Stories.CrossedNamed.Count);
        context.People.Count().ShouldBe(Stories.Everybody.Count + Stories.CrossedPeople.Count);

        context.Affiliations.Count().ShouldBe(6 + Stories.CrossedAffiliations.Count);

        foreach (var title in Stories.Crossed)
        {
            var expected = Stories.CrossedLinks
                .Where(link => link.Meeting == title)
                .Select(link => (link.Node, link.Role));
            var stored = context.MeetingNodes
                .Where(link => link.MeetingId == stories.MeetingId(title))
                .ToArray()
                .Select(link => (Node: stories.NodeName(link.NodeId), link.Role));

            stored.ShouldBe(expected, ignoreOrder: true, customMessage: title);
        }
    }

    [Fact]
    public void A_meeting_that_is_work_of_a_job_and_about_a_degree_is_found_by_both()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteTheCrossingsToo(context);

        stories.Under(context, "Maestría en Datos").ShouldBe([Stories.JobAndDegree]);
        stories.Under(context, "Facultad de Ingeniería")
            .ShouldBe([Stories.Class, Stories.JobAndDegree], ignoreOrder: true);
        stories.Under(context, "Coati").ShouldContain(Stories.JobAndDegree);
        stories.Under(context, "TechSed").ShouldContain(Stories.JobAndDegree);
    }

    [Fact]
    public void Somebody_with_three_affiliations_is_still_one_person_on_one_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteTheCrossingsToo(context);

        var noa = stories.PersonId("Noa");

        context.Affiliations
            .Where(affiliation => affiliation.PersonId == noa)
            .ToArray()
            .Select(affiliation => stories.NodeName(affiliation.OrganizationId))
            .ShouldBe(["Orchard", "TechSed", "Facultad de Ingeniería"], ignoreOrder: true);

        context.MeetingPeople
            .Where(named => named.PersonId == noa)
            .Select(named => named.MeetingId)
            .Distinct()
            .ToArray()
            .Select(stories.MeetingName)
            .ShouldBe([Stories.JobAndDegree]);
    }

    [Fact]
    public void A_meeting_can_be_work_of_one_employer_and_across_the_table_from_the_other()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteTheCrossingsToo(context);

        stories.Under(context, "TechSed").ShouldContain(Stories.BothMyEmployers);
        stories.Under(context, "Orchard").ShouldContain(Stories.BothMyEmployers);

        var sam = stories.PersonId("Sam");
        context.Affiliations.Count(affiliation => affiliation.PersonId == sam && affiliation.EndedAt == null)
            .ShouldBe(2);

        var filed = context.MeetingNodes
            .Where(link => link.MeetingId == stories.MeetingId(Stories.BothMyEmployers))
            .ToArray()
            .Select(link => (stories.NodeName(link.NodeId), link.Role));

        filed.ShouldBe(
            [("Coati", MeetingNodeRole.WorkOf), ("Orchard", MeetingNodeRole.Counterpart)],
            ignoreOrder: true);
    }

    [Fact]
    public void Which_side_a_link_is_on_survives_the_crossing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteTheCrossingsToo(context);

        var degree = context.MeetingNodes.Single(link =>
            link.MeetingId == stories.MeetingId(Stories.JobAndDegree)
            && link.NodeId == stories.NodeId("Maestría en Datos"));

        degree.Role.ShouldBe(MeetingNodeRole.About);
    }

    [Fact]
    public void Nothing_says_which_of_somebodys_affiliations_they_were_in_the_room_under()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Stories.WriteTheCrossingsToo(context);

        Sql.Strings(context, "SELECT name FROM pragma_table_info('meeting_people');")
            .ShouldBe(["meeting_id", "person_id", "role", "created_at"], ignoreOrder: true);
    }

    [Fact]
    public void The_thirteen_still_answer_what_they_answered_with_the_crossings_beside_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteTheCrossingsToo(context);

        stories.Under(context, "Orchard").ShouldBe(
            [Stories.Selling, Stories.TwoCompanies, Stories.Support, Stories.BothMyEmployers],
            ignoreOrder: true);

        stories.Under(context, "TechSed").ShouldBe(
            [
                Stories.Interviewing, Stories.TwoProjects, Stories.Selling, Stories.Team,
                Stories.Dismissal, Stories.OneToOne, Stories.Daily, Stories.Support,
                Stories.JobAndDegree, Stories.BothMyEmployers,
            ],
            ignoreOrder: true);

        stories.Under(context, "Coati").ShouldBe(
            [Stories.TwoProjects, Stories.Team, Stories.Daily, Stories.JobAndDegree, Stories.BothMyEmployers],
            ignoreOrder: true);

        stories.Under(context, "Huemul").ShouldBe([Stories.TwoProjects]);

        context.MeetingPeople
            .Where(named => named.PersonId == stories.PersonId("Sam"))
            .Select(named => named.MeetingId)
            .Distinct()
            .ToArray()
            .Select(stories.MeetingName)
            .ShouldBe([Stories.Team, Stories.BothMyEmployers], ignoreOrder: true);
    }
}
