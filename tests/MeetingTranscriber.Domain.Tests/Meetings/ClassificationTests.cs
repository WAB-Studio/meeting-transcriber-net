using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Tests.Meetings;

public class ClassificationTests
{
    private static readonly UtcTimestamp Now = At(2026, 8, 6);

    private static readonly UtcTimestamp Joined = At(2024, 3, 1);

    private static readonly UtcTimestamp Left = At(2025, 6, 30);

    [Fact]
    public void A_root_is_at_the_top_with_nothing_above_it()
    {
        var organization = Root(NodeKind.Organization, "TechSed");

        organization.Depth.ShouldBe(0);
        organization.ParentId.ShouldBeNull();
        organization.ParentKind.ShouldBeNull();
        organization.ParentDepth.ShouldBeNull();
    }

    [Fact]
    public void Work_with_no_organization_over_it_is_a_root_of_its_own()
    {
        Should.NotThrow(() => Root(NodeKind.Initiative, "an unpaid side project"));
    }

    [Fact]
    public void A_topic_is_never_a_root_because_it_would_be_a_subject_of_nothing()
    {
        Should.Throw<ClassificationException>(() => Root(NodeKind.Topic, "an incident"));
    }

    [Fact]
    public void A_child_takes_its_place_from_the_parent_and_not_from_the_caller()
    {
        var organization = Root(NodeKind.Organization, "TechSed");
        var initiative = Under(organization, NodeKind.Initiative, "Coati");
        var topic = Under(initiative, NodeKind.Topic, "the outage on Friday");

        initiative.Depth.ShouldBe(1);
        initiative.ParentId.ShouldBe(organization.Id);
        initiative.ParentKind.ShouldBe(NodeKind.Organization);
        initiative.ParentDepth.ShouldBe(0);

        topic.Depth.ShouldBe(2);
        topic.ParentDepth.ShouldBe(1);
        topic.ParentKind.ShouldBe(NodeKind.Initiative);
    }

    [Theory]
    [InlineData(NodeKind.Organization, NodeKind.Organization)]
    [InlineData(NodeKind.Organization, NodeKind.Topic)]
    [InlineData(NodeKind.Initiative, NodeKind.Organization)]
    [InlineData(NodeKind.Initiative, NodeKind.Initiative)]
    public void The_classes_go_organization_initiative_topic_and_no_other_way(NodeKind parent, NodeKind child)
    {
        var root = Root(NodeKind.Organization, "TechSed");
        var under = parent is NodeKind.Organization ? root : Under(root, NodeKind.Initiative, "Coati");

        Should.Throw<ClassificationException>(() => Under(under, child, "out of order"));
    }

    [Fact]
    public void Nothing_hangs_off_a_topic_at_all()
    {
        var topic = Under(Under(Root(NodeKind.Organization, "TechSed"), NodeKind.Initiative, "Coati"), NodeKind.Topic, "an outage");

        foreach (var kind in Enum.GetValues<NodeKind>())
        {
            Should.Throw<ClassificationException>(() => Under(topic, kind, "too deep"));
        }
    }

    [Fact]
    public void A_node_kind_nothing_answers_for_stops_rather_than_reading_as_a_refusal()
    {
        var stopped = Should.Throw<ArgumentOutOfRangeException>(() => Node.Holds((NodeKind)0));

        stopped.ParamName.ShouldBe("kind");
        stopped.Message.ShouldContain("kind");
    }

    [Fact]
    public void A_node_without_a_name_is_not_a_node()
    {
        Should.Throw<ArgumentException>(() => Root(NodeKind.Organization, "  "));
        Should.Throw<ArgumentException>(() => Under(Root(NodeKind.Organization, "TechSed"), NodeKind.Initiative, ""));
    }

    [Fact]
    public void Somebody_is_at_an_organization_and_nothing_else()
    {
        var organization = Root(NodeKind.Organization, "TechSed");
        var initiative = Under(organization, NodeKind.Initiative, "Coati");
        var person = Somebody();

        var affiliation = Affiliation.At(Guid.NewGuid(), person, organization, Now);
        affiliation.PersonId.ShouldBe(person.Id);
        affiliation.OrganizationId.ShouldBe(organization.Id);
        affiliation.OrganizationKind.ShouldBe(NodeKind.Organization);

        Should.Throw<ClassificationException>(() => Affiliation.At(Guid.NewGuid(), person, initiative, Now));
    }

    [Fact]
    public void Somebody_can_be_at_two_organizations_at_once()
    {
        var person = Somebody();
        var one = Affiliation.At(Guid.NewGuid(), person, Root(NodeKind.Organization, "TechSed"), Now);
        var other = Affiliation.At(Guid.NewGuid(), person, Root(NodeKind.Organization, "A Client"), Now);

        one.Held(Now).ShouldBeTrue();
        other.Held(Now).ShouldBeTrue();
    }

    [Fact]
    public void An_affiliation_open_at_both_ends_holds_whenever_it_is_asked()
    {
        var affiliation = Affiliation.At(Guid.NewGuid(), Somebody(), Root(NodeKind.Organization, "TechSed"), Now);

        affiliation.Held(Joined).ShouldBeTrue();
        affiliation.Held(Left).ShouldBeTrue();
        affiliation.Held(Now).ShouldBeTrue();
    }

    [Fact]
    public void An_affiliation_that_ended_stops_holding_the_moment_it_did()
    {
        var affiliation = Affiliation.At(
            Guid.NewGuid(), Somebody(), Root(NodeKind.Organization, "TechSed"), Now, from: Joined, until: Left);

        affiliation.Held(At(2024, 2, 29)).ShouldBeFalse();
        affiliation.Held(Joined).ShouldBeTrue();
        affiliation.Held(At(2025, 6, 29)).ShouldBeTrue();
        affiliation.Held(Left).ShouldBeFalse();
        affiliation.Held(Now).ShouldBeFalse();
    }

    [Fact]
    public void An_affiliation_cannot_end_before_it_started()
    {
        var affiliation = Affiliation.At(
            Guid.NewGuid(), Somebody(), Root(NodeKind.Organization, "TechSed"), Now, from: Left);

        Should.Throw<ClassificationException>(() => affiliation.Ended(Joined));
    }

    private static UtcTimestamp At(int year, int month, int day) =>
        UtcTimestamp.From(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));

    private static Person Somebody() =>
        new() { Id = Guid.NewGuid(), DisplayName = "Renée", CreatedAt = Now, UpdatedAt = Now };

    private static Node Root(NodeKind kind, string name) => Node.Root(Guid.NewGuid(), kind, name, Now);

    private static Node Under(Node parent, NodeKind kind, string name) =>
        Node.Under(Guid.NewGuid(), parent, kind, name, Now);
}
