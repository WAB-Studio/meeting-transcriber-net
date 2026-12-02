using MeetingTranscriber.Domain.Meetings.Classification;

namespace MeetingTranscriber.Domain.Meetings.Shapes;

public static class MeetingShapes
{
    public static ShapeOpens Opens(MeetingShape shape) => shape switch
    {
        MeetingShape.Class =>
            new ShapeOpens(1, 0, 0, [new PersonSlot(Attended: true, Subject: false, PlaceName.Teacher)]),

        MeetingShape.CasualCatchUp => new ShapeOpens(0, 0, 0, []),

        MeetingShape.InterviewAsCandidate =>
            new ShapeOpens(0, 1, 0, [new PersonSlot(Attended: true, Subject: false, PlaceName.Interviewer)]),

        MeetingShape.InterviewAsInterviewer =>
            new ShapeOpens(1, 0, 0, [new PersonSlot(Attended: true, Subject: false, PlaceName.Candidate)]),

        MeetingShape.TwoProjects => new ShapeOpens(2, 0, 0, []),

        MeetingShape.SellingToAClient =>
            new ShapeOpens(1, 1, 0, [new PersonSlot(Attended: true, Subject: false, PlaceName.Contact)]),

        MeetingShape.TeamMeeting =>
            new ShapeOpens(1, 0, 0, [new PersonSlot(Attended: true, Subject: false, PlaceName.Person)]),

        MeetingShape.Conference => new ShapeOpens(0, 0, 1, []),

        MeetingShape.BetweenTwoCompanies => new ShapeOpens(0, 2, 0, []),

        MeetingShape.HumanResources =>
            new ShapeOpens(1, 0, 0, [new PersonSlot(Attended: false, Subject: true, PlaceName.Person)]),

        MeetingShape.RecurringOneToOne =>
            new ShapeOpens(1, 0, 0, [new PersonSlot(Attended: true, Subject: true, PlaceName.Person)]),

        MeetingShape.Daily => new ShapeOpens(1, 0, 0, []),

        MeetingShape.AfterSalesSupport => new ShapeOpens(1, 1, 0, []),

        MeetingShape.FilledByHand => new ShapeOpens(0, 0, 0, []),

        _ => throw new InvalidOperationException($"No shape table has an answer for '{shape}'."),
    };

    public static ShapeNames Names(MeetingShape? shape)
    {
        if (shape is not { } lit || lit is MeetingShape.FilledByHand)
        {
            return new ShapeNames(
                new Dictionary<MeetingNodeRole, IReadOnlyList<PlaceName>>
                {
                    [MeetingNodeRole.WorkOf] = [PlaceName.Organization, PlaceName.Project, PlaceName.Topic],
                    [MeetingNodeRole.Counterpart] =
                        [PlaceName.OtherOrganization, PlaceName.Project, PlaceName.Topic],
                    [MeetingNodeRole.About] = [PlaceName.Organization, PlaceName.Project, PlaceName.Topic],
                },
                []);
        }

        var somebody = Opens(lit).Somebody.Select(slot => slot.Name).ToArray();

        return lit switch
        {
            MeetingShape.Class => Of(somebody, workOf: [PlaceName.University, PlaceName.Course]),
            MeetingShape.CasualCatchUp => Of(somebody),
            MeetingShape.InterviewAsCandidate => Of(somebody, counterpart: [PlaceName.Company]),
            MeetingShape.InterviewAsInterviewer =>
                Of(somebody, workOf: [PlaceName.Company, PlaceName.Project]),
            MeetingShape.TwoProjects =>
                Of(somebody, workOf: [PlaceName.Organization, PlaceName.Project]),
            MeetingShape.SellingToAClient => Of(
                somebody,
                workOf: [PlaceName.Company, PlaceName.Project],
                counterpart: [PlaceName.Client]),
            MeetingShape.TeamMeeting => Of(somebody, workOf: [PlaceName.Company, PlaceName.Team]),
            MeetingShape.Conference =>
                Of(somebody, about: [PlaceName.Organizer, PlaceName.Conference]),
            MeetingShape.BetweenTwoCompanies => Of(somebody, counterpart: [PlaceName.Company]),
            MeetingShape.HumanResources => Of(somebody, workOf: [PlaceName.Company]),
            MeetingShape.RecurringOneToOne => Of(somebody, workOf: [PlaceName.Company]),
            MeetingShape.Daily => Of(somebody, workOf: [PlaceName.Company, PlaceName.Project]),
            MeetingShape.AfterSalesSupport => Of(
                somebody,
                workOf: [PlaceName.Company, PlaceName.Project, PlaceName.Case],
                counterpart: [PlaceName.Client]),
            _ => throw new InvalidOperationException($"No shape table has names for '{lit}'."),
        };
    }

    public static NodeKind Holds(PlaceName name) => name switch
    {
        PlaceName.Organization or PlaceName.University or PlaceName.Company or PlaceName.Client
            or PlaceName.Organizer or PlaceName.OtherOrganization => NodeKind.Organization,
        PlaceName.Project or PlaceName.Course or PlaceName.Team or PlaceName.Conference => NodeKind.Initiative,
        PlaceName.Topic or PlaceName.Case => NodeKind.Topic,
        _ => throw new ArgumentOutOfRangeException(
            nameof(name), name, "That name is for somebody, or is not a name, and is never a node."),
    };

    private static ShapeNames Of(
        IReadOnlyList<PlaceName> somebody,
        PlaceName[]? workOf = null,
        PlaceName[]? counterpart = null,
        PlaceName[]? about = null)
    {
        var levels = new Dictionary<MeetingNodeRole, IReadOnlyList<PlaceName>>();

        if (workOf is not null)
        {
            levels[MeetingNodeRole.WorkOf] = workOf;
        }

        if (counterpart is not null)
        {
            levels[MeetingNodeRole.Counterpart] = counterpart;
        }

        if (about is not null)
        {
            levels[MeetingNodeRole.About] = about;
        }

        return new ShapeNames(levels, somebody);
    }
}
