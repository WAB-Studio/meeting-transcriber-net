namespace MeetingTranscriber.Domain.Meetings.Classification;

public sealed record ChosenPerson(Guid? PersonId, bool Attended, bool Subject)
{
    public static readonly ChosenPerson Empty = new(null, Attended: true, Subject: false);

    public bool Carries(MeetingPersonRole role) => role switch
    {
        MeetingPersonRole.Attended => Attended,
        MeetingPersonRole.Subject => Subject,
        _ => throw new InvalidOperationException($"A place for somebody has no answer for '{role}'."),
    };

    public ChosenPerson Flipped(MeetingPersonRole role) => role switch
    {
        MeetingPersonRole.Attended => this with { Attended = !Attended },
        MeetingPersonRole.Subject => this with { Subject = !Subject },
        _ => throw new InvalidOperationException($"A place for somebody has no answer for '{role}'."),
    };
}
