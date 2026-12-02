using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed class MeetingLinkRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public MeetingNode Link(Guid meetingId, Node node, MeetingNodeRole role)
    {
        var existing = context.MeetingNodes.Find(meetingId, node.Id, role);
        if (existing is not null)
        {
            return existing;
        }

        var link = new MeetingNode
        {
            MeetingId = meetingId,
            NodeId = node.Id,
            Role = role,
            CreatedAt = Now,
        };

        context.MeetingNodes.Add(link);
        context.SaveChanges();
        return link;
    }

    public void Unlink(Guid meetingId, Node node, MeetingNodeRole role)
    {
        if (context.MeetingNodes.Find(meetingId, node.Id, role) is { } link)
        {
            context.MeetingNodes.Remove(link);
            context.SaveChanges();
        }
    }

    public MeetingPerson Name(Guid meetingId, Person person, MeetingPersonRole role)
    {
        var existing = context.MeetingPeople.Find(meetingId, person.Id, role);
        if (existing is not null)
        {
            return existing;
        }

        var named = new MeetingPerson
        {
            MeetingId = meetingId,
            PersonId = person.Id,
            Role = role,
            CreatedAt = Now,
        };

        context.MeetingPeople.Add(named);
        context.SaveChanges();
        return named;
    }

    public void Unname(Guid meetingId, Person person, MeetingPersonRole role)
    {
        if (context.MeetingPeople.Find(meetingId, person.Id, role) is { } named)
        {
            context.MeetingPeople.Remove(named);
            context.SaveChanges();
        }
    }
}
