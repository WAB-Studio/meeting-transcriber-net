using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed record VoicesAsHeard(
    Meeting Meeting,
    SpeakerMap Voices,
    AudioAvailability TheRecording,
    FileInfo? Audio,
    IReadOnlyList<Person> Everybody,
    IReadOnlyList<Node> Organizations);

public sealed record VoiceAnswer(string Label, Guid? PersonId);

public sealed class MeetingVoices(CorpusDbContext context, TimeProvider clock)
{
    public VoicesAsHeard Of(Guid meetingId)
    {
        var reading = new MeetingReading(context, clock);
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

        return new VoicesAsHeard(meeting, voices, recorded, audio, everybody, organizations);
    }

    public SpeakerMap Heard(Guid meetingId)
    {
        var reading = new MeetingReading(context, clock);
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

    public int Save(Guid meetingId, IReadOnlyList<VoiceAnswer> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);

        var human = new HumanLayer(context, clock);
        using var saving = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var voices = Heard(meetingId);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var answer in answers)
        {
            if (!seen.Add(answer.Label))
            {
                throw new ArgumentException(
                    $"'{answer.Label}' was answered twice in one save, so nothing was named.",
                    nameof(answers));
            }

            if (voices.ForLabel(answer.Label) is null)
            {
                throw new ArgumentException(
                    $"Meeting {meetingId} has no voice under '{answer.Label}', so nothing was named.",
                    nameof(answers));
            }
        }

        var wanted = answers
            .Where(answer => answer.PersonId is not null)
            .Select(answer => answer.PersonId!.Value)
            .Distinct()
            .ToArray();

        var people = context.People.Where(person => wanted.Contains(person.Id)).ToDictionary(person => person.Id);

        foreach (var id in wanted.Where(id => !people.ContainsKey(id)))
        {
            throw new ArgumentException($"This corpus holds no person {id}.", nameof(answers));
        }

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

                human.Assign(meetingId, answer.Label, people[personId]);
                changed++;
            }
            else if (voice.PersonId is not null)
            {
                human.Unassign(meetingId, answer.Label);
                changed++;
            }
        }

        saving?.Commit();
        return changed;
    }
}
