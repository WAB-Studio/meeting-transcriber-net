namespace MeetingTranscriber.Domain.Meetings;

public sealed record PersonCandidate(Person Person, IReadOnlyList<Guid> Organizations, bool MetSomebodyHere);
