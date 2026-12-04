using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

// Every write to the meeting types and to which meeting carries one. A type is a tag on the Nodex note,
// so what changes a meeting's types marks its note as owed.
public sealed class MeetingTypeRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    // The names of the meeting's types, by name.
    public static IReadOnlyList<string> OfMeeting(CorpusDbContext context, Guid meetingId) =>
        [.. context.MeetingTypeLinks.Where(link => link.MeetingId == meetingId)
            .Join(context.MeetingTypes, link => link.MeetingTypeId, type => type.Id, (_, type) => type.Name)
            .AsEnumerable()
            .Order(StringComparer.OrdinalIgnoreCase)];

    public MeetingType Create(string name)
    {
        if (Named(name) is { } taken)
        {
            throw new LabelException(LabelRefusal.NameTaken, $"There is already a type \"{taken.Name}\".");
        }

        var now = Now;
        var type = new MeetingType { Id = Guid.NewGuid(), Name = name.Trim(), CreatedAt = now, UpdatedAt = now };
        context.MeetingTypes.Add(type);
        context.SaveChanges();
        return type;
    }

    // Renamed to the name of another type, the two become one: its meetings take that type, and it goes.
    public void Rename(Guid typeId, string name)
    {
        var meetings = MeetingsOf(typeId);

        if (Named(name) is { } same && same.Id != typeId)
        {
            var there = MeetingsOf(same.Id);
            context.MeetingTypeLinks.AddRange(context.MeetingTypeLinks
                .Where(link => link.MeetingTypeId == typeId && !there.Contains(link.MeetingId))
                .AsEnumerable()
                .Select(link => new MeetingTypeLink { MeetingId = link.MeetingId, MeetingTypeId = same.Id, CreatedAt = link.CreatedAt }));
            context.SaveChanges();
            context.MeetingTypes.Where(type => type.Id == typeId).ExecuteDelete();
        }
        else
        {
            var type = context.MeetingTypes.Find(typeId)!;
            type.Name = name.Trim();
            type.UpdatedAt = Now;
            context.SaveChanges();
        }

        NodexOutbox.Requeue(context, meetings, Now);
    }

    public void Delete(Guid typeId)
    {
        var meetings = MeetingsOf(typeId);
        context.MeetingTypes.Where(type => type.Id == typeId).ExecuteDelete();
        NodexOutbox.Requeue(context, meetings, Now);
    }

    public void TypeMeeting(Guid meeting, IEnumerable<Guid> types)
    {
        var wanted = types.ToHashSet();
        var held = context.MeetingTypeLinks.Where(link => link.MeetingId == meeting).ToArray();

        if (held.Select(link => link.MeetingTypeId).ToHashSet().SetEquals(wanted))
        {
            return;
        }

        context.MeetingTypeLinks.RemoveRange(held.Where(link => !wanted.Contains(link.MeetingTypeId)));
        context.MeetingTypeLinks.AddRange(wanted
            .Where(type => held.All(link => link.MeetingTypeId != type))
            .Select(type => new MeetingTypeLink { MeetingId = meeting, MeetingTypeId = type, CreatedAt = Now }));
        context.SaveChanges();

        NodexOutbox.Requeue(context, [meeting], Now);
    }

    // The column folds ASCII case only; this folds every letter, so "Organización" finds "ORGANIZACIÓN".
    public MeetingType? Named(string name) => context.MeetingTypes.AsEnumerable()
        .FirstOrDefault(type => string.Equals(type.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    private Guid[] MeetingsOf(Guid typeId) =>
        [.. context.MeetingTypeLinks.Where(link => link.MeetingTypeId == typeId).Select(link => link.MeetingId)];
}
