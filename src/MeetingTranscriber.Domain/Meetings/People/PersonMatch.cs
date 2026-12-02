namespace MeetingTranscriber.Domain.Meetings.People;

public sealed record PersonMatch(
    Person Person,
    double Resemblance,
    bool SharesAnOrganization,
    bool MetSomebodyHere);
