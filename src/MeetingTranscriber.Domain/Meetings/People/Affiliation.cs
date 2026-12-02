using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.People;

public class Affiliation
{
    private Affiliation()
    {
    }

    public Guid Id { get; private set; }

    public Guid PersonId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public NodeKind OrganizationKind { get; private set; }

    public UtcTimestamp? StartedAt { get; private set; }

    public UtcTimestamp? EndedAt { get; private set; }

    public UtcTimestamp CreatedAt { get; private set; }

    public static Affiliation At(
        Guid id, Person person, Node organization, UtcTimestamp now, UtcTimestamp? from = null, UtcTimestamp? until = null) => new()
        {
            Id = id,
            PersonId = person.Id,
            OrganizationId = organization.Id,
            OrganizationKind = NodeKind.Organization,
            StartedAt = from,
            EndedAt = until,
            CreatedAt = now,
        };

    public bool Held(UtcTimestamp at) =>
        (StartedAt is not { } start || start <= at) && (EndedAt is not { } end || at < end);
}
