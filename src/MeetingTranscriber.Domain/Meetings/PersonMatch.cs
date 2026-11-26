namespace MeetingTranscriber.Domain.Meetings;

public sealed record PersonMatch(
    Person Person,
    double Resemblance,
    bool SharesAnOrganization,
    bool MetSomebodyHere);
