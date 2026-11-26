using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Recording.Editing;

public sealed class PersonDirectory(TimeProvider clock) : IPersonDirectory
{
    public PeopleAround Around(DirectoryInfo root, PersonLookupContext openedOver)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        return KnownPeople.Around(context, openedOver);
    }

    public Guid Add(DirectoryInfo root, string name, Node? organization, UtcTimestamp? since)
    {
        using var context = CorpusDatabase.Open(root);
        using var writing = context.Database.BeginTransaction();

        var people = new PersonRepository(context, clock);
        var person = people.Add(name);

        if (organization is not null)
        {
            people.Join(person, organization, since);
        }

        writing.Commit();
        return person.Id;
    }

    public Person? Rename(DirectoryInfo root, Person person, string displayName)
    {
        Person? renamed;
        Guid[] ordered;

        using (var context = CorpusDatabase.Open(root))
        using (var renaming = context.Database.BeginTransaction())
        {
            renamed = new PersonRepository(context, clock).Rename(person, displayName);
            if (renamed is null)
            {
                return null;
            }

            var namedOn = context.SpeakerAssignments
                .Where(row => row.PersonId == person.Id)
                .Select(row => row.MeetingId)
                .Distinct()
                .ToArray();

            ordered = context.Meetings
                .Where(meeting => namedOn.Contains(meeting.Id)
                    && context.Utterances.Any(turn => turn.MeetingId == meeting.Id))
                .OrderBy(meeting => meeting.StartedAt)
                .ThenBy(meeting => meeting.Id)
                .Select(meeting => meeting.Id)
                .ToArray();

            renaming.Commit();
        }

        var again = Rerenderer.Each(root, ordered, UtcTimestamp.From(clock.GetUtcNow()));

        if (again.NotRendered.Count > 0)
        {
            var stillTheOldName = again.NotRendered.Select(refused => refused.Meeting).ToArray();

            throw new RenderException(
                $"{person.Id} was renamed to \"{displayName}\", but could not be rendered again for "
                + $"{stillTheOldName.Length} meeting(s): {string.Join(", ", stillTheOldName)}. "
                + "The next launch renders each one again.",
                stillTheOldName);
        }

        return renamed;
    }
}
