using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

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
        Guid id,
        Person person,
        Node organization,
        UtcTimestamp now,
        UtcTimestamp? from = null,
        UtcTimestamp? until = null)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(organization);

        if (organization.Kind is not NodeKind.Organization)
        {
            throw new ClassificationException(
                $"'{person.DisplayName}' cannot be at '{organization.Name}': it is a {organization.Kind}, not an {NodeKind.Organization}.");
        }

        var affiliation = new Affiliation
        {
            Id = id,
            PersonId = person.Id,
            OrganizationId = organization.Id,
            OrganizationKind = NodeKind.Organization,
            StartedAt = from,
            CreatedAt = now,
        };

        if (until is { } end)
        {
            affiliation.Ended(end);
        }

        return affiliation;
    }

    public void Ended(UtcTimestamp at)
    {
        if (StartedAt is { } start && at < start)
        {
            throw new ClassificationException($"An affiliation cannot end at {at} and have started at {start}.");
        }

        EndedAt = at;
    }

    public bool Held(UtcTimestamp at) =>
        (StartedAt is not { } start || start <= at) && (EndedAt is not { } end || at < end);
}
