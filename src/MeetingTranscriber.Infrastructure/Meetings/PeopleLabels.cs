using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

// A person carries labels two ways: set by hand, or learned from the meetings they spoke in. The
// learned ones are read from those meetings every time and never stored, so they never drift.
public static class PeopleLabels
{
    public static ILookup<Guid, Guid> Manual(CorpusDbContext context) =>
        context.PersonLabels.AsNoTracking().ToArray().ToLookup(link => link.PersonId, link => link.LabelId);

    public static ILookup<Guid, Guid> Learned(CorpusDbContext context) =>
        context.SpeakerAssignments
            .Join(context.MeetingLabels, voice => voice.MeetingId, link => link.MeetingId, (voice, link) => new { voice.PersonId, link.LabelId })
            .Distinct()
            .ToArray()
            .ToLookup(row => row.PersonId, row => row.LabelId);
}
