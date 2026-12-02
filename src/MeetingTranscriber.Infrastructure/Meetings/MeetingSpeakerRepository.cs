using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record MeetingSpeakers(
    Meeting Meeting,
    SpeakerMap Voices,
    AudioAvailability TheRecording,
    FileInfo? Audio,
    IReadOnlyList<Person> Everybody,
    IReadOnlyList<Node> Organizations);

public sealed record SpeakerChoice(string Label, Guid? PersonId);

public sealed class MeetingSpeakerRepository(CorpusDbContext context, TimeProvider clock)
{
    public MeetingSpeakers Of(Guid meetingId)
    {
        var reading = new MeetingRepository(context, clock);
        var meeting = reading.Row(meetingId);
        var voices = Heard(meetingId);
        var audio = reading.Audio(meetingId, out var recorded);

        var named = context.MeetingPeople
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId)
            .Select(row => row.PersonId)
            .ToHashSet();

        var timesNamed = new MeetingClassificationRepository(context, clock).PeopleUsed();

        var everybody = context.People
            .AsNoTracking()
            .ToArray()
            .OrderByDescending(person => named.Contains(person.Id))
            .ThenByDescending(person => timesNamed.GetValueOrDefault(person.Id))
            .ThenBy(person => person.DisplayName, StringComparer.Ordinal)
            .ThenBy(person => person.Id)
            .ToArray();

        var organizations = CorpusNodes.All(context)
            .Where(node => node.Kind is NodeKind.Organization)
            .OrderBy(node => node.Name)
            .ToArray();

        return new MeetingSpeakers(meeting, voices, recorded, audio, everybody, organizations);
    }

    public SpeakerMap Heard(Guid meetingId)
    {
        var reading = new MeetingRepository(context, clock);
        var meeting = reading.Row(meetingId);
        var turns = reading.EveryTurn(meetingId);

        var assigned = context.SpeakerAssignments
            .AsNoTracking()
            .Where(row => row.MeetingId == meetingId)
            .Join(
                context.People.AsNoTracking(),
                row => row.PersonId,
                person => person.Id,
                (row, person) => new VoiceAssignment(row.SpeakerLabel, person.Id, person.DisplayName, row.AssignedBy))
            .ToArray();

        return SpeakerMap.Of(meeting.SourceProfile, turns, assigned);
    }

    // Runs inside the caller's transaction, which re-renders the transcript after it.
    public int Save(Guid meetingId, IReadOnlyList<SpeakerChoice> answers)
    {
        var assignments = new SpeakerAssignmentRepository(context, clock);
        var voices = Heard(meetingId);

        var wanted = answers.Select(answer => answer.PersonId).OfType<Guid>().Distinct().ToArray();
        var people = context.People.Where(person => wanted.Contains(person.Id)).ToDictionary(person => person.Id);

        var changed = 0;

        foreach (var answer in answers)
        {
            var voice = voices.ForLabel(answer.Label)!;

            if (answer.PersonId is { } personId)
            {
                if (voice.PersonId == personId && !voice.SettledByTheRecording)
                {
                    continue;
                }

                assignments.Assign(meetingId, answer.Label, people[personId]);
                changed++;
            }
            else if (voice.PersonId is not null)
            {
                assignments.Unassign(meetingId, answer.Label);
                changed++;
            }
        }

        return changed;
    }
}
