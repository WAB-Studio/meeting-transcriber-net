using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed class SpeakerAssignmentRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public SpeakerAssignment? AssignMicrophone(
        Guid meetingId,
        SourceProfile profile,
        IEnumerable<SpeechSegment> segments)
    {
        if (Speakers.Resolve(profile, segments) is not { } mine
            || context.People.FirstOrDefault(person => person.IsMe) is not { } me)
        {
            return null;
        }

        return Assign(meetingId, mine, me, SpeakerAssignmentSource.Channel);
    }

    public SpeakerAssignment Assign(
        Guid meetingId,
        string speakerLabel,
        Person person,
        SpeakerAssignmentSource assignedBy = SpeakerAssignmentSource.Person)
    {
        var existing = context.SpeakerAssignments.Find(meetingId, speakerLabel);
        if (existing is not null)
        {
            // The microphone's own answer never overrides a name a person gave.
            if (assignedBy is SpeakerAssignmentSource.Channel
                && existing.AssignedBy is SpeakerAssignmentSource.Person)
            {
                return existing;
            }

            existing.PersonId = person.Id;
            existing.AssignedBy = assignedBy;
            existing.AssignedAt = Now;
            context.SaveChanges();
            return existing;
        }

        var assignment = new SpeakerAssignment
        {
            MeetingId = meetingId,
            SpeakerLabel = speakerLabel,
            PersonId = person.Id,
            AssignedBy = assignedBy,
            AssignedAt = Now,
        };

        context.SpeakerAssignments.Add(assignment);
        context.SaveChanges();
        return assignment;
    }

    public void Unassign(Guid meetingId, string speakerLabel)
    {
        if (context.SpeakerAssignments.Find(meetingId, speakerLabel) is { } assignment)
        {
            context.SpeakerAssignments.Remove(assignment);
            context.SaveChanges();
        }
    }

    public int RemoveUnusedAssignments(Guid meetingId)
    {
        var gone = context.SpeakerAssignments
            .Where(row => row.MeetingId == meetingId
                && !context.Utterances.Any(turn =>
                    turn.MeetingId == meetingId && turn.SpeakerLabel == row.SpeakerLabel))
            .ExecuteDelete();

        // ExecuteDelete bypasses the change tracker; rows it already holds would be saved back.
        foreach (var read in context.ChangeTracker.Entries<SpeakerAssignment>()
            .Where(entry => entry.State is EntityState.Unchanged
                && entry.Entity.MeetingId == meetingId)
            .ToArray())
        {
            read.State = EntityState.Detached;
        }

        return gone;
    }
}
