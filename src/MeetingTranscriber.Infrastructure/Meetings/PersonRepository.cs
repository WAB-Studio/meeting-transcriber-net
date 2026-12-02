using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed class PersonRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public Person? Me() => context.People.FirstOrDefault(person => person.IsMe);

    public Person SetMe(string displayName)
    {
        var name = displayName.Trim();
        var now = Now;

        if (Me() is { } me)
        {
            me.DisplayName = name;
            me.UpdatedAt = now;
            context.SaveChanges();
            NodexOutbox.Requeue(
                context,
                context.SpeakerAssignments.Where(row => row.PersonId == me.Id).Select(row => row.MeetingId).Distinct().ToArray(),
                now);
            return me;
        }

        var person = new Person
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            IsMe = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

        context.People.Add(person);
        context.SaveChanges();
        return person;
    }

    public Person Add(string displayName)
    {
        var now = Now;
        var person = new Person
        {
            Id = Guid.NewGuid(),
            DisplayName = displayName,
            CreatedAt = now,
            UpdatedAt = now,
        };

        context.People.Add(person);
        context.SaveChanges();
        return person;
    }

    public Person? Rename(Person person, string displayName)
    {
        if (context.People.Find(person.Id) is not { } stored)
        {
            return null;
        }

        stored.DisplayName = displayName;
        stored.UpdatedAt = Now;
        context.SaveChanges();
        return stored;
    }

    public Affiliation Join(Person person, Node organization, UtcTimestamp? from = null)
    {
        var affiliation = Affiliation.At(Guid.NewGuid(), person, organization, Now, from);
        context.Affiliations.Add(affiliation);
        context.SaveChanges();
        return affiliation;
    }
}
