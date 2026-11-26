using MeetingTranscriber.Domain.Meetings;

namespace MeetingTranscriber.Domain.Meetings.People;

public sealed record PersonLookupContext(
    Guid Meeting,
    IReadOnlyCollection<Guid> PeopleOnTheDraft,
    IReadOnlyCollection<Guid> NodesOnTheDraft,
    IReadOnlySet<Guid> NotOffered);
