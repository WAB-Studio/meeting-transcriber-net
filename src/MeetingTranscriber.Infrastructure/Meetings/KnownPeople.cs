using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public static class KnownPeople
{
    public static IReadOnlyList<PersonCandidate> Around(CorpusDbContext context, PersonLookupContext over)
    {
        var appearances = context.SpeakerAssignments.AsNoTracking()
            .Select(voice => new { voice.MeetingId, voice.PersonId })
            .ToList();
        var me = new PersonRepository(context, TimeProvider.System).Me()?.Id;

        var here = appearances
            .Where(seen => seen.MeetingId == over.Meeting)
            .Select(seen => seen.PersonId)
            .Concat(over.PeopleOnTheDraft)
            .Where(person => person != me)
            .ToHashSet();

        var withSomebodyHere = appearances
            .Where(seen => seen.MeetingId != over.Meeting && seen.PersonId != me)
            .GroupBy(seen => seen.MeetingId)
            .SelectMany(meeting =>
            {
                var present = meeting.Select(seen => seen.PersonId).ToHashSet();
                return present.Where(person => present.Any(other => other != person && here.Contains(other)));
            })
            .ToHashSet();

        return
        [
            .. context.People.AsNoTracking().ToList()
                .Select(person => new PersonCandidate(person, withSomebodyHere.Contains(person.Id))),
        ];
    }
}
