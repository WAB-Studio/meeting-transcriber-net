namespace MeetingTranscriber.Domain.Meetings.People;

public sealed record PersonLookupContext(Guid Meeting, IReadOnlyCollection<Guid> PeopleOnTheDraft);
