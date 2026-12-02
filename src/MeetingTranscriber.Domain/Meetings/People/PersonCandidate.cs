namespace MeetingTranscriber.Domain.Meetings.People;

public sealed record PersonCandidate(Person Person, IReadOnlyList<Guid> Organizations, bool MetSomebodyHere);
