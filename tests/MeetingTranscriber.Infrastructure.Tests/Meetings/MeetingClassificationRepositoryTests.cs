using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Infrastructure.Tests.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public class MeetingClassificationRepositoryTests
{
    [Fact]
    public void Each_of_the_thirteen_saved_from_the_screen_leaves_the_corpus_holding_what_the_stories_hold()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);

        using var reading = corpus.Open();

        reading.MeetingNodes.Count().ShouldBe(Stories.Links.Count);
        reading.MeetingPeople.Count().ShouldBe(Stories.Named.Count);

        foreach (var title in Stories.All)
        {
            var expected = Stories.Links
                .Where(link => link.Meeting == title)
                .Select(link => (link.Node, link.Role));
            var stored = reading.MeetingNodes
                .Where(link => link.MeetingId == stories.MeetingId(title))
                .ToArray()
                .Select(link => (Node: stories.NodeName(link.NodeId), link.Role));

            stored.ShouldBe(expected, ignoreOrder: true, customMessage: title);

            var named = Stories.Named
                .Where(row => row.Meeting == title)
                .Select(row => (row.Person, row.Role));
            var namings = reading.MeetingPeople
                .Where(row => row.MeetingId == stories.MeetingId(title))
                .ToArray()
                .Select(row => (Person: stories.PersonName(row.PersonId), row.Role));

            namings.ShouldBe(named, ignoreOrder: true, customMessage: title);
        }
    }

    [Fact]
    public void The_person_using_this_install_is_no_row_on_any_meeting()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);

        using var reading = corpus.Open();
        var me = new CorpusEditor(reading, TimeProvider.System).Me().ShouldNotBeNull();

        me.DisplayName.ShouldBe("Renée");
        reading.MeetingPeople.Any(row => row.PersonId == me.Id).ShouldBeFalse();
        stories.PersonId("Renée").ShouldBe(me.Id);
    }

    [Fact]
    public void A_person_carries_the_affiliation_that_held_the_day_the_meeting_happened()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);
        var theInterview = TheDayOfTheInterview(context);

        var read = new MeetingClassificationRepository(context, TimeProvider.System).Of(theInterview);
        var vikram = read.Everybody.Single(person => person.Person.Id == stories.PersonId("Vikram"));

        vikram.Belonged.Select(at => at.Organization.Name).ShouldBe(["Northwind"]);
    }

    [Fact]
    public void Somebody_at_two_places_at_once_carries_both()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);

        var read = new MeetingClassificationRepository(context, TimeProvider.System)
            .Of(stories.MeetingId(Stories.Team));

        read.Everybody
            .Single(person => person.Person.Id == stories.PersonId("Sam"))
            .Belonged
            .Select(at => at.Organization.Name)
            .ShouldBe(["Orchard", "TechSed"], ignoreOrder: true);
    }

    [Fact]
    public void A_path_is_read_from_the_deepest_node_up_to_its_root()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);

        using var reading = corpus.Open();
        var filing = new MeetingClassificationRepository(reading, TimeProvider.System)
            .Filing(stories.MeetingId(Stories.Support));

        filing
            .Single(filed => filed.Role is MeetingNodeRole.WorkOf)
            .Path.Nodes.Select(node => node.Name)
            .ShouldBe(["TechSed", "Soporte", "ticket #4312"]);

        filing
            .Single(filed => filed.Role is MeetingNodeRole.Counterpart)
            .Path.Nodes.Select(node => node.Name)
            .ShouldBe(["Orchard"]);
    }

    [Fact]
    public void The_places_a_meeting_can_be_corrected_in_run_root_first_each_once()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);

        using var reading = corpus.Open();
        var places = new MeetingClassificationRepository(reading, TimeProvider.System)
            .Places(stories.MeetingId(Stories.Support));

        places.Select(place => string.Join(" > ", place.Path)).ShouldBe(
        [
            "TechSed",
            "TechSed > Soporte",
            "TechSed > Soporte > ticket #4312",
            "Orchard",
        ]);

        places.Select(place => place.Node).Distinct().Count().ShouldBe(places.Count);
    }

    [Fact]
    public void A_nodes_path_comes_back_root_first()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditor(context, UtcTimestamp.From(DateTimeOffset.UtcNow));
        var organization = human.Root(NodeKind.Organization, "acme");
        var initiative = human.Under(organization, NodeKind.Initiative, "migración");
        var topic = human.Under(initiative, NodeKind.Topic, "corte de agosto");

        var path = new MeetingClassificationRepository(context, TimeProvider.System).PathTo(topic.Id);

        path.Nodes.Select(node => node.Name).ShouldBe(["acme", "migración", "corte de agosto"]);
    }

    [Fact]
    public void A_node_this_corpus_does_not_hold_has_no_path()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var missing = Guid.NewGuid();

        Should.Throw<ClassificationException>(
                () => new MeetingClassificationRepository(context, TimeProvider.System).PathTo(missing))
            .Message.ShouldContain(missing.ToString());
    }

    [Fact]
    public void What_the_screen_reads_back_is_the_same_paths_the_meeting_screen_draws()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);

        using var reading = corpus.Open();
        var classifying = new MeetingClassificationRepository(reading, TimeProvider.System);
        var support = stories.MeetingId(Stories.Support);

        var drawn = classifying.Filing(support)
            .Where(filed => filed.Role is MeetingNodeRole.WorkOf)
            .Select(filed => filed.Path.Nodes.Select(node => node.Id).ToArray());

        var held = classifying.Of(support).Chosen.WorkOf.Select(path => path.Nodes.ToArray());

        held.ShouldBe(drawn);
    }

    [Fact]
    public void Saving_the_same_classification_twice_writes_nothing_the_second_time()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);

        var first = Rows(corpus);

        using (var again = corpus.Open())
        {
            Refile(again, stories);
        }

        Rows(corpus).ShouldBe(first);
    }

    [Fact]
    public void Taking_one_link_off_leaves_the_others()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);
        var twoProjects = stories.MeetingId(Stories.TwoProjects);

        using (var editing = corpus.Open())
        {
            new MeetingClassificationRepository(editing, TimeProvider.System).Save(
                twoProjects,
                MeetingFiling.Empty with
                {
                    WorkOf = [new ChosenPath([stories.NodeId("Coati")])],
                });
        }

        using var reading = corpus.Open();

        reading.MeetingNodes
            .Where(link => link.MeetingId == twoProjects)
            .ToArray()
            .Select(link => stories.NodeName(link.NodeId))
            .ShouldBe(["Coati"]);
    }

    [Fact]
    public void Nothing_is_filed_when_somebody_on_the_screen_is_not_in_the_corpus()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);
        var daily = stories.MeetingId(Stories.Daily);

        var filing = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([stories.NodeId("Coati")])],
            Somebody = [new ChosenPerson(Guid.NewGuid(), Attended: true, Subject: false)],
        };

        Should.Throw<ArgumentException>(
            () => new MeetingClassificationRepository(context, TimeProvider.System).Save(daily, filing));

        using var reading = corpus.Open();
        reading.MeetingNodes.Count(link => link.MeetingId == daily).ShouldBe(0);
    }

    [Fact]
    public void A_node_the_corpus_does_not_hold_is_refused_rather_than_linked()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);
        var daily = stories.MeetingId(Stories.Daily);

        var filing = MeetingFiling.Empty with { WorkOf = [new ChosenPath([Guid.NewGuid()])] };

        Should.Throw<ArgumentException>(
            () => new MeetingClassificationRepository(context, TimeProvider.System).Save(daily, filing));

        using var reading = corpus.Open();
        reading.MeetingNodes.Count(link => link.MeetingId == daily).ShouldBe(0);
    }

    [Fact]
    public void Leaving_it_unclassified_takes_every_link_and_every_naming_off_that_meeting_and_no_other()
    {
        using var corpus = new TemporaryCorpus();
        var stories = Fill(corpus);
        var oneToOne = stories.MeetingId(Stories.OneToOne);

        using (var editing = corpus.Open())
        {
            new MeetingClassificationRepository(editing, TimeProvider.System).Save(oneToOne, MeetingFiling.Empty);
        }

        using var reading = corpus.Open();

        reading.MeetingNodes.Count(link => link.MeetingId == oneToOne).ShouldBe(0);
        reading.MeetingPeople.Count(row => row.MeetingId == oneToOne).ShouldBe(0);

        reading.MeetingNodes.Count().ShouldBe(
            Stories.Links.Count(link => link.Meeting != Stories.OneToOne));
        reading.MeetingPeople.Count().ShouldBe(
            Stories.Named.Count(row => row.Meeting != Stories.OneToOne));
    }

    [Fact]
    public void A_meeting_this_corpus_does_not_have_is_said_so_rather_than_read_as_empty()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Stories.WriteWithNothingFiled(context);

        Should.Throw<MeetingStageException>(
            () => new MeetingClassificationRepository(context, TimeProvider.System).Of(Guid.NewGuid()));
    }

    [Fact]
    public void A_meeting_nothing_was_filed_under_reads_as_nothing_rather_than_refusing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);

        var classifying = new MeetingClassificationRepository(context, TimeProvider.System);
        var casual = stories.MeetingId(Stories.Casual);

        classifying.Filing(casual).ShouldBeEmpty();

        var chosen = classifying.Of(casual).Chosen;

        chosen.Links.ShouldBeEmpty();
        chosen.Named.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_this_corpus_does_not_have_is_not_filed_either()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);

        var filing = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([stories.NodeId("Coati")])],
        };

        Should.Throw<MeetingStageException>(
            () => new MeetingClassificationRepository(context, TimeProvider.System).Save(Guid.NewGuid(), filing));

        using var reading = corpus.Open();
        reading.MeetingNodes.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_filed_under_a_misspelt_node_reads_the_corrected_name()
    {
        using var corpus = new TemporaryCorpus();
        Guid daily;
        Guid techsed;
        Guid coati;

        using (var editing = corpus.OpenMigrated())
        {
            var stories = Stories.WriteWithNothingFiled(editing);
            daily = stories.MeetingId(Stories.Daily);
            techsed = stories.NodeId("TechSed");
            coati = stories.NodeId("Coati");

            new MeetingClassificationRepository(editing, TimeProvider.System)
                .Save(daily, MeetingFiling.Empty with { WorkOf = [new ChosenPath([coati])] });

            new CorpusEditor(editing, TimeProvider.System)
                .Rename(editing.Nodes.Single(node => node.Id == coati), "Coatí")
                .ShouldNotBeNull();
        }

        using var reading = corpus.Open();
        var read = new MeetingClassificationRepository(reading, TimeProvider.System).Of(daily);

        read.Chosen.WorkOf.Single().Nodes.ShouldBe([techsed, coati]);
        read.Tree.Single(node => node.Id == coati).Name.ShouldBe("Coatí");
    }

    [Fact]
    public void Which_person_a_meeting_names_and_which_way_is_changed_after_the_fact()
    {
        using var corpus = new TemporaryCorpus();
        Guid daily;
        Guid vikram;

        using (var editing = corpus.OpenMigrated())
        {
            var stories = Stories.WriteWithNothingFiled(editing);
            daily = stories.MeetingId(Stories.Daily);
            vikram = stories.PersonId("Vikram");

            var classifying = new MeetingClassificationRepository(editing, TimeProvider.System);

            classifying.Save(daily, MeetingFiling.Empty with
            {
                Somebody = [new ChosenPerson(vikram, Attended: true, Subject: false)],
            });

            classifying.Save(daily, MeetingFiling.Empty with
            {
                Somebody = [new ChosenPerson(vikram, Attended: false, Subject: true)],
            });
        }

        using var reading = corpus.Open();
        var named = new MeetingClassificationRepository(reading, TimeProvider.System).Of(daily).Chosen.Somebody.Single();

        named.PersonId.ShouldBe(vikram);
        named.Attended.ShouldBeFalse();
        named.Subject.ShouldBeTrue();
    }

    [Fact]
    public void An_initiative_stands_as_a_root()
    {
        using var corpus = new TemporaryCorpus();
        Guid daily;
        Guid coati;

        using (var editing = corpus.OpenMigrated())
        {
            var stories = Stories.WriteWithNothingFiled(editing);
            daily = stories.MeetingId(Stories.Daily);
            coati = new CorpusEditor(editing, TimeProvider.System).Root(NodeKind.Initiative, "Coatí suelto").Id;

            new MeetingClassificationRepository(editing, TimeProvider.System)
                .Save(daily, MeetingFiling.Empty with { WorkOf = [new ChosenPath([coati])] });
        }

        using var reading = corpus.Open();
        var read = new MeetingClassificationRepository(reading, TimeProvider.System).Of(daily);

        read.Chosen.WorkOf.Single().Nodes.ShouldBe([coati]);
        read.Tree.Single(node => node.Id == coati).Kind.ShouldBe(NodeKind.Initiative);
    }

    [Fact]
    public void How_often_a_node_was_used_under_a_role_is_read()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditor(context, TimeProvider.System);
        var often = human.Root(NodeKind.Organization, "TechSed");
        var once = human.Root(NodeKind.Organization, "Acme");
        var started = UtcTimestamp.From(new DateTimeOffset(2026, 9, 25, 9, 0, 0, TimeSpan.Zero));

        var first = MeetingRows.Recorded(context, started, ["uno"]);
        var second = MeetingRows.Recorded(context, started + Duration.FromMilliseconds(60_000), ["dos"]);
        var third = MeetingRows.Recorded(context, started + Duration.FromMilliseconds(120_000), ["tres"]);

        human.Link(first, often, MeetingNodeRole.WorkOf);
        human.Link(second, often, MeetingNodeRole.WorkOf);
        human.Link(third, often, MeetingNodeRole.Counterpart);
        human.Link(third, once, MeetingNodeRole.Counterpart);

        var read = new MeetingClassificationRepository(context, TimeProvider.System).Of(first);

        read.NodesUsed[(often.Id, MeetingNodeRole.WorkOf)].ShouldBe(2);
        read.NodesUsed[(often.Id, MeetingNodeRole.Counterpart)].ShouldBe(1);
        read.NodesUsed[(once.Id, MeetingNodeRole.Counterpart)].ShouldBe(1);
        read.NodesUsed.ContainsKey((once.Id, MeetingNodeRole.WorkOf)).ShouldBeFalse();
    }

    [Fact]
    public void How_often_somebody_was_named_is_read()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var human = new CorpusEditor(context, TimeProvider.System);
        var regular = human.Add("Vikram");
        var passing = human.Add("Priya");
        var started = UtcTimestamp.From(new DateTimeOffset(2026, 9, 25, 9, 0, 0, TimeSpan.Zero));

        var first = MeetingRows.Recorded(context, started, ["uno"]);
        var second = MeetingRows.Recorded(context, started + Duration.FromMilliseconds(60_000), ["dos"]);

        human.Name(first, regular, MeetingPersonRole.Attended);
        human.Name(first, regular, MeetingPersonRole.Subject);
        human.Name(second, regular, MeetingPersonRole.Attended);
        human.Name(second, passing, MeetingPersonRole.Attended);

        var read = new MeetingClassificationRepository(context, TimeProvider.System).Of(first);

        read.PeopleUsed[regular.Id].ShouldBe(2);
        read.PeopleUsed[passing.Id].ShouldBe(1);
    }

    private static Stories Fill(TemporaryCorpus corpus)
    {
        using var context = corpus.OpenMigrated();
        var stories = Stories.WriteWithNothingFiled(context);

        Refile(context, stories);
        return stories;
    }

    private static void Refile(CorpusDbContext context, Stories stories)
    {
        var classifying = new MeetingClassificationRepository(context, TimeProvider.System);

        foreach (var title in Stories.All)
        {
            classifying.Save(stories.MeetingId(title), AsTheScreenWouldHoldIt(title, stories));
        }
    }

    private static MeetingFiling AsTheScreenWouldHoldIt(string title, Stories stories)
    {
        IReadOnlyList<ChosenPath> Column(MeetingNodeRole role) =>
        [
            .. Stories.Links
                .Where(link => link.Meeting == title && link.Role == role)
                .Select(link => new ChosenPath([stories.NodeId(link.Node)])),
        ];

        return new MeetingFiling(
            null,
            Column(MeetingNodeRole.WorkOf),
            Column(MeetingNodeRole.Counterpart),
            Column(MeetingNodeRole.About),
            [
                .. Stories.Named
                    .Where(named => named.Meeting == title)
                    .GroupBy(named => named.Person)
                    .Select(person => new ChosenPerson(
                        stories.PersonId(person.Key),
                        person.Any(named => named.Role is MeetingPersonRole.Attended),
                        person.Any(named => named.Role is MeetingPersonRole.Subject))),
            ]);
    }

    private static string[] Rows(TemporaryCorpus corpus)
    {
        using var context = corpus.Open();

        return
        [
            .. context.MeetingNodes
                .ToArray()
                .Select(link => $"{link.MeetingId} {link.NodeId} {link.Role} {link.CreatedAt}")
                .Concat(context.MeetingPeople
                    .ToArray()
                    .Select(row => $"{row.MeetingId} {row.PersonId} {row.Role} {row.CreatedAt}"))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static Guid TheDayOfTheInterview(CorpusDbContext context)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            Title = "la entrevista, el día que fue",
            StartedAt = Stories.Interviewed,
            SourceProfile = SourceProfile.Multichannel,
            Language = "es",
            CreatedAt = Stories.Interviewed,
            UpdatedAt = Stories.Interviewed,
        };

        context.Meetings.Add(meeting);
        context.SaveChanges();
        return meeting.Id;
    }
}
