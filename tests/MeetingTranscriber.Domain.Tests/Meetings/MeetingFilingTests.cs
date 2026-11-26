
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Shapes;

namespace MeetingTranscriber.Domain.Tests.Meetings;

public class MeetingFilingTests
{
    private static readonly Guid Company = Guid.NewGuid();

    private static readonly Guid Project = Guid.NewGuid();

    private static readonly Guid Ticket = Guid.NewGuid();

    private static readonly Guid Jo = Guid.NewGuid();

    [Fact]
    public void A_path_with_nothing_in_it_is_no_link()
    {
        var filing = MeetingFiling.Empty with
        {
            WorkOf = [ChosenPath.Empty],
            Counterpart = [ChosenPath.Empty],
            About = [ChosenPath.Empty],
        };

        filing.Links.ShouldBeEmpty();
    }

    [Fact]
    public void A_link_is_made_on_the_deepest_node_of_the_path()
    {
        var filing = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([Company, Project, Ticket])],
        };

        filing.Links.ShouldBe([(Ticket, MeetingNodeRole.WorkOf)]);
    }

    [Fact]
    public void The_same_node_twice_under_one_role_is_one_link()
    {
        var filing = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([Company]), new ChosenPath([Company])],
        };

        filing.Links.ShouldBe([(Company, MeetingNodeRole.WorkOf)]);
    }

    [Fact]
    public void The_same_node_under_two_roles_is_two_links()
    {
        var filing = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([Company])],
            Counterpart = [new ChosenPath([Company])],
        };

        filing.Links.ShouldBe(
            [(Company, MeetingNodeRole.WorkOf), (Company, MeetingNodeRole.Counterpart)],
            ignoreOrder: true);
    }

    [Fact]
    public void Every_column_a_link_can_be_drawn_in_is_one_this_record_has()
    {
        foreach (var role in Enum.GetValues<MeetingNodeRole>())
        {
            Should.NotThrow(() => MeetingFiling.Empty.Column(role), role.ToString());
        }
    }

    [Fact]
    public void A_role_that_is_not_one_of_the_three_has_no_column() =>
        Should.Throw<InvalidOperationException>(
            () => MeetingFiling.Empty.Column((MeetingNodeRole)99));

    [Fact]
    public void Somebody_who_attended_and_is_the_subject_is_two_rows()
    {
        var filing = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(Jo, Attended: true, Subject: true)],
        };

        filing.Named.ShouldBe(
            [(Jo, MeetingPersonRole.Attended), (Jo, MeetingPersonRole.Subject)],
            ignoreOrder: true);
    }

    [Fact]
    public void Every_way_somebody_can_be_named_has_a_place_on_a_filing()
    {
        var filing = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(Jo, Attended: true, Subject: true)],
        };

        filing.Named.Select(named => named.Role)
            .ShouldBe(Enum.GetValues<MeetingPersonRole>(), ignoreOrder: true);
    }

    [Fact]
    public void A_place_nobody_was_put_in_names_nobody()
    {
        var filing = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(null, Attended: true, Subject: true)],
        };

        filing.Named.ShouldBeEmpty();
    }

    [Fact]
    public void Filling_from_a_classification_put_by_takes_no_answer_away()
    {
        var other = Guid.NewGuid();
        var filed = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([Company, Project])],
            Somebody = [new ChosenPerson(Jo, Attended: false, Subject: true)],
        };
        var kept = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([Company, Project]), new ChosenPath([other])],
            Counterpart = [new ChosenPath([Ticket])],
            Somebody = [new ChosenPerson(Jo, Attended: true, Subject: false)],
        };

        var after = filed.FilledFrom(kept);

        after.Shape.ShouldBeNull();
        Down(after.WorkOf).ShouldBe([[Company, Project], [other]]);
        Down(after.Counterpart).ShouldBe([[Ticket]]);
        after.Somebody.ShouldBe([new ChosenPerson(Jo, Attended: false, Subject: true)]);
    }

    [Fact]
    public void A_person_standing_with_nothing_ticked_takes_what_the_kept_classification_says_of_them()
    {
        var filed = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(Jo, Attended: false, Subject: false)],
        };
        var kept = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(Jo, Attended: true, Subject: false)],
        };

        filed.FilledFrom(kept).Somebody.ShouldBe([new ChosenPerson(Jo, Attended: true, Subject: false)]);
    }

    [Fact]
    public void A_person_standing_with_nothing_ticked_and_not_kept_stays_on_the_draft()
    {
        var other = Guid.NewGuid();
        var filed = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(Jo, Attended: false, Subject: false)],
        };
        var kept = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(other, Attended: true, Subject: false)],
        };

        filed.FilledFrom(kept).Somebody.ShouldBe(
            [
                new ChosenPerson(Jo, Attended: false, Subject: false),
                new ChosenPerson(other, Attended: true, Subject: false),
            ]);
    }

    [Fact]
    public void Filling_an_empty_draft_from_a_classification_put_by_files_what_it_holds()
    {
        var kept = MeetingFiling.Empty with
        {
            About = [new ChosenPath([Ticket])],
            Somebody = [new ChosenPerson(Jo, Attended: true, Subject: true)],
        };

        var after = MeetingFiling.Empty.FilledFrom(kept);

        after.Links.ShouldBe(kept.Links);
        after.Named.ShouldBe(kept.Named, ignoreOrder: true);
        after.Somebody.ShouldBe(kept.Somebody);
    }

    [Fact]
    public void Somebody_on_the_screen_who_neither_attended_nor_is_the_subject_is_filed_as_nothing()
    {
        var filing = MeetingFiling.Empty with
        {
            Somebody = [new ChosenPerson(Jo, Attended: false, Subject: false)],
        };

        filing.Named.ShouldBeEmpty();
    }

    [Fact]
    public void Choosing_a_shape_opens_its_slots_and_files_nothing()
    {
        var filing = MeetingFiling.Empty.ShapedBy(MeetingShape.SellingToAClient);

        filing.Shape.ShouldBe(MeetingShape.SellingToAClient);
        filing.WorkOf.ShouldBe([ChosenPath.Empty]);
        filing.Counterpart.ShouldBe([ChosenPath.Empty]);
        filing.About.ShouldBeEmpty();

        filing.Somebody.ShouldBe([new ChosenPerson(null, Attended: true, Subject: false)]);
        filing.Links.ShouldBeEmpty();
        filing.Named.ShouldBeEmpty();
    }

    [Fact]
    public void A_second_shape_shows_what_it_asks_for_and_not_the_one_before_it()
    {
        var filing = MeetingFiling.Empty
            .ShapedBy(MeetingShape.TwoProjects)
            .ShapedBy(MeetingShape.Conference);

        filing.WorkOf.ShouldBeEmpty();
        filing.About.ShouldBe([ChosenPath.Empty]);
    }

    [Fact]
    public void A_shape_pressed_over_a_filing_that_is_already_there_takes_nothing_away()
    {
        var filed = MeetingFiling.Empty with
        {
            WorkOf = [new ChosenPath([Company, Project])],
            Counterpart = [new ChosenPath([Ticket])],
            Somebody = [new ChosenPerson(Jo, Attended: true, Subject: true)],
        };

        var after = filed.ShapedBy(MeetingShape.Daily);

        Down(after.WorkOf).ShouldBe(Down(filed.WorkOf));
        Down(after.Counterpart).ShouldBe(Down(filed.Counterpart));
        after.Somebody.ShouldBe(filed.Somebody);
        after.Links.ShouldBe(filed.Links, ignoreOrder: true);
        after.Named.ShouldBe(filed.Named, ignoreOrder: true);
    }

    [Fact]
    public void A_shape_opens_the_places_a_filing_is_still_short_of()
    {
        var filed = MeetingFiling.Empty with { WorkOf = [new ChosenPath([Company])] };

        Down(filed.ShapedBy(MeetingShape.TwoProjects).WorkOf).ShouldBe([[Company], []]);

        Down(filed.ShapedBy(MeetingShape.Conference).WorkOf).ShouldBe([[Company]]);
    }

    [Fact]
    public void A_shape_that_puts_somebody_on_the_meeting_opens_a_place_with_nobody_in_it()
    {
        var slot = MeetingFiling.Empty
            .ShapedBy(MeetingShape.HumanResources)
            .Somebody
            .ShouldHaveSingleItem();

        slot.PersonId.ShouldBeNull();
        slot.Subject.ShouldBeTrue();
    }

    [Theory]
    [InlineData(MeetingNodeRole.WorkOf)]
    [InlineData(MeetingNodeRole.Counterpart)]
    [InlineData(MeetingNodeRole.About)]
    public void One_column_is_replaced_and_the_others_are_left_as_they_were(MeetingNodeRole role)
    {
        var filing = new MeetingFiling(
            null,
            [new ChosenPath([Company])],
            [new ChosenPath([Project])],
            [new ChosenPath([Ticket])],
            []);

        var after = filing.With(role, [new ChosenPath([Jo])]);

        Down(after.Column(role)).ShouldBe([[Jo]]);

        foreach (var other in Enum.GetValues<MeetingNodeRole>().Where(found => found != role))
        {
            Down(after.Column(other)).ShouldBe(Down(filing.Column(other)), customMessage: other.ToString());
        }
    }

    [Fact]
    public void A_column_that_is_not_one_of_the_three_cannot_be_replaced() =>
        Should.Throw<InvalidOperationException>(
            () => MeetingFiling.Empty.With((MeetingNodeRole)99, [ChosenPath.Empty]));

    [Theory]
    [InlineData(MeetingPersonRole.Attended)]
    [InlineData(MeetingPersonRole.Subject)]
    public void One_way_of_being_named_is_turned_over_and_the_other_is_left_alone(MeetingPersonRole role)
    {
        var place = new ChosenPerson(Jo, Attended: false, Subject: false);
        var after = place.Flipped(role);

        after.Carries(role).ShouldBeTrue();
        after.Flipped(role).ShouldBe(place);

        foreach (var other in Enum.GetValues<MeetingPersonRole>().Where(found => found != role))
        {
            after.Carries(other).ShouldBeFalse(other.ToString());
        }
    }

    [Fact]
    public void A_way_of_being_named_that_is_not_one_of_the_two_is_refused()
    {
        var place = new ChosenPerson(Jo, Attended: true, Subject: false);

        Should.Throw<InvalidOperationException>(() => place.Carries((MeetingPersonRole)99));
        Should.Throw<InvalidOperationException>(() => place.Flipped((MeetingPersonRole)99));
    }

    [Fact]
    public void A_place_added_by_hand_has_nobody_in_it_and_says_they_were_there()
    {
        ChosenPerson.Empty.PersonId.ShouldBeNull();
        ChosenPerson.Empty.Carries(MeetingPersonRole.Attended).ShouldBeTrue();
        ChosenPerson.Empty.Carries(MeetingPersonRole.Subject).ShouldBeFalse();
    }

    private static IReadOnlyList<Guid[]> Down(IReadOnlyList<ChosenPath> column) =>
        [.. column.Select(path => path.Nodes.ToArray())];
}
