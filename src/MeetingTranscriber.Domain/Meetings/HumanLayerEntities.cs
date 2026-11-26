using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public class Person
{
    public Guid Id { get; set; }

    public required string DisplayName { get; set; }

    public bool IsMe { get; set; }

    public UtcTimestamp CreatedAt { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}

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

public class MeetingPerson
{
    public Guid MeetingId { get; set; }

    public Guid PersonId { get; set; }

    public MeetingPersonRole Role { get; set; } = MeetingPersonRole.Attended;

    public UtcTimestamp CreatedAt { get; set; }
}

public class SpeakerAssignment
{
    public Guid MeetingId { get; set; }

    public required string SpeakerLabel { get; set; }

    public Guid PersonId { get; set; }

    public SpeakerAssignmentSource AssignedBy { get; set; }

    public UtcTimestamp AssignedAt { get; set; }
}

public class ActionItemProgress : IExtractionPosition
{
    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public ActionItemState State { get; set; } = ActionItemState.Open;

    public Guid? OwnerPersonId { get; set; }

    public UtcTimestamp UpdatedAt { get; set; }
}

public class TerminologyCorrection
{
    public Guid Id { get; set; }

    public Guid? NodeId { get; set; }

    public Guid? MeetingId { get; set; }

    public required string WrongText { get; set; }

    public required string CorrectText { get; set; }

    public TerminologyMatchMode MatchMode { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
