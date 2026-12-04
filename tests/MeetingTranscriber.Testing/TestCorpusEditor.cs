using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

// Every repository a test arranges a corpus through, behind one object so setup reads as one list.
public sealed class TestCorpusEditor(CorpusDbContext context, TimeProvider clock)
{
    private readonly PersonRepository people = new(context, clock);
    private readonly SpeakerAssignmentRepository assignments = new(context, clock);
    private readonly TerminologyRepository terminology = new(context, clock);
    private readonly MeetingRepository meetings = new(context, clock);

    public TestCorpusEditor(CorpusDbContext context, UtcTimestamp at)
        : this(context, new FrozenClock(at))
    {
    }

    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public Label Label(string name, Label? parent = null)
    {
        var label = new Label { Id = Guid.NewGuid(), ParentId = parent?.Id, Name = name, CreatedAt = Now, UpdatedAt = Now };
        context.Labels.Add(label);
        context.SaveChanges();
        return label;
    }

    public void LabelMeeting(Guid meetingId, Label label)
    {
        context.MeetingLabels.Add(new MeetingLabel { MeetingId = meetingId, LabelId = label.Id, CreatedAt = Now });
        context.SaveChanges();
    }

    public void LabelPerson(Person person, Label label)
    {
        context.PersonLabels.Add(new PersonLabel { PersonId = person.Id, LabelId = label.Id, CreatedAt = Now });
        context.SaveChanges();
    }

    public Person? Me() => people.Me();

    public Person SetMe(string displayName) => people.SetMe(displayName);

    public Person Add(string displayName) => people.Add(displayName);

    public Person? Rename(Person person, string displayName) => people.Rename(person, displayName);

    public SpeakerAssignment? AssignMicrophone(Guid meetingId, SourceProfile profile, IEnumerable<SpeechSegment> segments) =>
        assignments.AssignMicrophone(meetingId, profile, segments);

    public SpeakerAssignment Assign(
        Guid meetingId,
        string speakerLabel,
        Person person,
        SpeakerAssignmentSource assignedBy = SpeakerAssignmentSource.Person) =>
        assignments.Assign(meetingId, speakerLabel, person, assignedBy);

    public void Unassign(Guid meetingId, string speakerLabel) => assignments.Unassign(meetingId, speakerLabel);

    public int RemoveUnusedAssignments(Guid meetingId) => assignments.RemoveUnusedAssignments(meetingId);

    public TerminologyCorrection Correct(
        string wrongText,
        string correctText,
        TerminologyMatchMode matchMode = TerminologyMatchMode.Exact,
        Label? under = null,
        Guid? meetingId = null) =>
        terminology.Correct(wrongText, correctText, matchMode, under?.Id, meetingId);

    public void Drop(TerminologyCorrection correction) => terminology.Drop(correction);

    public void ShowSummary(Guid meetingId, Guid extractionRunId) => meetings.ShowSummary(meetingId, extractionRunId);

    public void Rename(Meeting meeting, string? title) => meetings.Rename(meeting, title);
}
