using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Recording.Editing;

public sealed class PersonDirectory(TimeProvider clock) : IPersonDirectory
{
    public IReadOnlyList<PersonCandidate> Around(DirectoryInfo root, PersonLookupContext openedOver)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        return KnownPeople.Around(context, openedOver);
    }

    public IReadOnlyList<ListedPerson> All(DirectoryInfo root)
    {
        using var context = CorpusDatabase.OpenReadOnly(root);
        var tree = LabelTree.Read(context);
        var manual = PeopleLabels.Manual(context);
        var learned = PeopleLabels.Learned(context);

        return context.People
            .Select(person => new
            {
                Person = person,
                Meetings = context.SpeakerAssignments.Where(row => row.PersonId == person.Id).Select(row => row.MeetingId).Distinct().Count(),
            })
            .AsEnumerable()
            .Select(listed => new ListedPerson(
                listed.Person,
                listed.Meetings,
                tree.Paths(tree.Deepest(learned[listed.Person.Id]).Except(manual[listed.Person.Id])),
                tree.Paths(manual[listed.Person.Id])))
            .OrderByDescending(listed => listed.Person.IsMe)
            .ThenBy(listed => listed.Person.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public Guid Add(DirectoryInfo root, string name)
    {
        using var context = CorpusDatabase.Open(root);
        return new PersonRepository(context, clock).Add(name).Id;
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

            ordered = NamedOn(context, person.Id);
            NodexOutbox.Requeue(context, ordered, renamed.UpdatedAt);
            renaming.Commit();
        }

        if (RenderAgain(root, ordered) is [_, ..] stillTheOldName)
        {
            throw new RenderException(
                $"{person.Id} was renamed to \"{displayName}\", but could not be rendered again for "
                + $"{stillTheOldName.Length} meeting(s): {string.Join(", ", stillTheOldName)}. "
                + "The next launch renders each one again.",
                stillTheOldName);
        }

        return renamed;
    }

    // A name lives on in every transcript.md it was rendered into, and the launch catch-up only notices
    // a name newer than the file, never a name that is gone: so the meetings are rendered again here.
    // Deleting the database row cascades to the person's voices and labels.
    public bool Delete(DirectoryInfo root, Person person)
    {
        Guid[] ordered;

        using (var context = CorpusDatabase.Open(root))
        using (var deleting = context.Database.BeginTransaction())
        {
            if (context.People.Find(person.Id) is not { } stored)
            {
                return false;
            }

            if (stored.IsMe)
            {
                throw new InvalidOperationException("The microphone's voice is named after me: rename me in Settings instead.");
            }

            ordered = NamedOn(context, person.Id);
            NodexOutbox.Requeue(context, ordered, UtcTimestamp.From(clock.GetUtcNow()));
            context.People.Remove(stored);
            context.SaveChanges();
            deleting.Commit();
        }

        if (RenderAgain(root, ordered) is [_, ..] stillTheName)
        {
            throw new RenderException(
                $"{person.Id} was deleted, but {stillTheName.Length} meeting(s) still show the name until rendered again: "
                + string.Join(", ", stillTheName),
                stillTheName);
        }

        return true;
    }

    private static Guid[] NamedOn(CorpusDbContext context, Guid person)
    {
        var namedOn = context.SpeakerAssignments
            .Where(row => row.PersonId == person)
            .Select(row => row.MeetingId)
            .Distinct()
            .ToArray();

        return context.Meetings
            .Where(meeting => namedOn.Contains(meeting.Id)
                && context.Utterances.Any(turn => turn.MeetingId == meeting.Id))
            .OrderBy(meeting => meeting.StartedAt)
            .ThenBy(meeting => meeting.Id)
            .Select(meeting => meeting.Id)
            .ToArray();
    }

    private Guid[] RenderAgain(DirectoryInfo root, Guid[] meetings) =>
        [.. Rerenderer.Each(root, meetings, UtcTimestamp.From(clock.GetUtcNow())).NotRendered.Select(refused => refused.Meeting)];
}
