using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

// The corpus as the classification left it, carried into projects and types: nothing the owner filed
// may be lost.
public class NestedLabelsMigrationTests
{
    private const string BeforeTheLabels = "20261202164742_NodexOutbox";

    private const string Meeting = "11111111-1111-1111-1111-111111111111";
    private const string OtherMeeting = "12121212-1212-1212-1212-121212121212";
    private const string ThirdMeeting = "13131313-1313-1313-1313-131313131313";
    private const string TechSed = "C6018907-35F9-45B5-AD94-8A07D21C7ABC";
    private const string Corresur = "B78F4719-B61B-4CE1-8EBE-7326FCAC0D67";
    private const string Demo = "9DC30475-FB39-4454-AC0B-F112D1349AB6";
    private const string LaterDemo = "9DC30475-FB39-4454-AC0B-F112D1349AB7";
    private const string Soporte = "5A5A5A5A-5A5A-5A5A-5A5A-5A5A5A5A5A5A";
    private const string LoneCorresur = "B08EF3DE-BE96-46D9-9CBB-856E9B01E296";
    private const string Renata = "33333333-3333-3333-3333-333333333333";
    private const string Template = "44444444-4444-4444-4444-444444444444";
    private const string UnderCorresur = "55555555-5555-5555-5555-555555555555";
    private const string InTheMeeting = "66666666-6666-6666-6666-666666666666";
    private const string Everywhere = "77777777-7777-7777-7777-777777777777";
    private const string UnderSoporte = "88888888-8888-8888-8888-888888888888";

    private const string When = "2026-03-04T14:00:00.000Z";
    private const string Later = "2026-03-05T14:00:00.000Z";

    [Fact]
    public void Organizations_initiatives_and_a_topic_a_correction_is_kept_to_become_projects_with_their_ids()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        Sql.Rows(context, "labels").ShouldBe(
        [
            $"{When}|{Corresur}|Corresur|{TechSed}|{When}",
            $"{When}|{LoneCorresur}|Corresur|<null>|{When}",
            $"{When}|{Soporte}|Soporte|{Corresur}|{When}",
            $"{When}|{TechSed}|TechSed|<null>|{When}",
        ],
        ignoreOrder: true);
    }

    [Fact]
    public void Topics_become_one_type_per_name_whatever_the_case_keeping_the_earliest()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        Sql.Rows(context, "meeting_types").ShouldBe([$"{When}|{Demo}|Demo|{When}"]);
    }

    [Fact]
    public void A_meeting_filed_under_a_topic_takes_its_type()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        Sql.Rows(context, "meeting_type_links").ShouldBe(
        [
            $"{Later}|{OtherMeeting}|{Demo}",
            $"{When}|{ThirdMeeting}|{Demo}",
        ],
        ignoreOrder: true);
    }

    // A meeting under TechSed › Corresur › Demo is still a Corresur meeting once Demo is a type; one
    // also filed under something deeper keeps only that, and every path is stored once.
    [Fact]
    public void A_meeting_keeps_its_projects_once_each_the_deepest_of_every_path()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        Sql.Rows(context, "meeting_labels").ShouldBe(
        [
            $"{When}|{Corresur}|{Meeting}",
            $"{When}|{LoneCorresur}|{Meeting}",
            $"{When}|{Soporte}|{OtherMeeting}",
            $"{When}|{LoneCorresur}|{ThirdMeeting}",
        ],
        ignoreOrder: true);
    }

    [Fact]
    public void Every_correction_survives_and_one_scoped_to_a_node_points_at_its_label()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        Sql.Rows(context, "terminology_corrections").ShouldBe(
        [
            $"Coati|{When}|{UnderCorresur}|{Corresur}|ignore_case|<null>|quati",
            $"Kwati|{When}|{InTheMeeting}|<null>|exact|{Meeting}|cuati",
            $"Nodex|{When}|{Everywhere}|<null>|exact|<null>|nodecs",
            $"FOB|{When}|{UnderSoporte}|{Soporte}|exact|<null>|fop",
        ],
        ignoreOrder: true);
    }

    [Fact]
    public void An_organization_somebody_still_belongs_to_becomes_their_label()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        Sql.Rows(context, "person_labels").ShouldBe([$"{When}|{TechSed}|{Renata}"]);
    }

    [Fact]
    public void Projects_and_types_are_searched_with_the_meetings_that_carry_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        CorpusSearch.Find(context, "TechSed", CorpusSearch.DefaultLimit)
            .Where(hit => hit.Source is SearchSource.Label)
            .Select(hit => hit.MeetingId.ToString().ToUpperInvariant())
            .ShouldBe([Meeting, OtherMeeting], ignoreOrder: true);
        CorpusSearch.Find(context, "demo", CorpusSearch.DefaultLimit)
            .Where(hit => hit.Source is SearchSource.Type)
            .Select(hit => hit.MeetingId.ToString().ToUpperInvariant())
            .ShouldBe([OtherMeeting, ThirdMeeting], ignoreOrder: true);
        LabelTree.OfMeeting(context, Guid.Parse(OtherMeeting)).ShouldHaveSingleItem()
            .Names.ShouldBe(["TechSed", "Corresur", "Soporte"]);
        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    [Fact]
    public void The_classification_tables_are_gone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = Migrated(corpus);

        var left = Sql.Strings(context, "SELECT name FROM sqlite_master;");

        left.ShouldNotContain(name => name.StartsWith("nodes", StringComparison.Ordinal));
        foreach (var gone in new[] { "meeting_nodes", "meeting_people", "affiliations", "templates", "template_nodes", "template_people", "topic_types" })
        {
            left.ShouldNotContain(gone);
        }
    }

    private static CorpusDbContext Migrated(TemporaryCorpus corpus)
    {
        var context = corpus.Open();
        context.GetService<IMigrator>().Migrate(BeforeTheLabels);
        Classified(context);
        context.Database.Migrate();
        return context;
    }

    // Two trees, a root initiative named like a project in the other one, two topics of one name in two
    // cases and a third one a correction is kept to, a meeting filed under a node in two roles and under
    // a node and the one above it, everything the classification could hold, and corrections of every scope.
    private static void Classified(CorpusDbContext context) => Sql.Execute(context, $"""
        INSERT INTO meetings (id, title, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
        VALUES ('{Meeting}', 'la de Corresur', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}'),
               ('{OtherMeeting}', 'la demo', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}'),
               ('{ThirdMeeting}', 'otra demo', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}');

        INSERT INTO nodes (id, kind, name, depth, parent_id, parent_kind, parent_depth, created_at, updated_at)
        VALUES ('{TechSed}', 'organization', 'TechSed', 0, NULL, NULL, NULL, '{When}', '{When}'),
               ('{Corresur}', 'initiative', 'Corresur', 1, '{TechSed}', 'organization', 0, '{When}', '{When}'),
               ('{Demo}', 'topic', 'Demo', 2, '{Corresur}', 'initiative', 1, '{When}', '{When}'),
               ('{Soporte}', 'topic', 'Soporte', 2, '{Corresur}', 'initiative', 1, '{When}', '{When}'),
               ('{LoneCorresur}', 'initiative', 'Corresur', 0, NULL, NULL, NULL, '{When}', '{When}'),
               ('{LaterDemo}', 'topic', 'demo', 1, '{LoneCorresur}', 'initiative', 0, '{Later}', '{Later}');

        INSERT INTO meeting_nodes (meeting_id, node_id, role, created_at)
        VALUES ('{Meeting}', '{Corresur}', 'work_of', '{When}'),
               ('{Meeting}', '{Corresur}', 'about', '{Later}'),
               ('{Meeting}', '{TechSed}', 'counterpart', '{When}'),
               ('{Meeting}', '{LoneCorresur}', 'counterpart', '{When}'),
               ('{OtherMeeting}', '{Demo}', 'counterpart', '{Later}'),
               ('{OtherMeeting}', '{Soporte}', 'about', '{When}'),
               ('{ThirdMeeting}', '{LaterDemo}', 'work_of', '{When}'),
               ('{ThirdMeeting}', '{LoneCorresur}', 'counterpart', '{Later}');

        INSERT INTO people (id, display_name, is_me, created_at, updated_at)
        VALUES ('{Renata}', 'Renata', 0, '{When}', '{When}');

        INSERT INTO affiliations (id, person_id, organization_id, organization_kind, started_at, ended_at, created_at)
        VALUES ('{Guid.NewGuid()}', '{Renata}', '{TechSed}', 'organization', NULL, NULL, '{When}'),
               ('{Guid.NewGuid()}', '{Renata}', '{TechSed}', 'organization', '2020-01-01T00:00:00.000Z', '2021-01-01T00:00:00.000Z', '{Later}');

        INSERT INTO meeting_people (meeting_id, person_id, role, created_at)
        VALUES ('{Meeting}', '{Renata}', 'attended', '{When}');

        INSERT INTO templates (id, name, created_at) VALUES ('{Template}', 'los de Corresur', '{When}');
        INSERT INTO template_nodes (template_id, node_id, role) VALUES ('{Template}', '{Corresur}', 'work_of');
        INSERT INTO template_people (template_id, person_id, role) VALUES ('{Template}', '{Renata}', 'attended');

        INSERT INTO terminology_corrections (id, node_id, meeting_id, wrong_text, correct_text, match_mode, created_at)
        VALUES ('{UnderCorresur}', '{Corresur}', NULL, 'quati', 'Coati', 'ignore_case', '{When}'),
               ('{UnderSoporte}', '{Soporte}', NULL, 'fop', 'FOB', 'exact', '{When}'),
               ('{InTheMeeting}', NULL, '{Meeting}', 'cuati', 'Kwati', 'exact', '{When}'),
               ('{Everywhere}', NULL, NULL, 'nodecs', 'Nodex', 'exact', '{When}');
        """);
}
