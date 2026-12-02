using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Templates;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

// Every repository a test arranges a corpus through, behind one object so setup reads as one list.
public sealed class TestCorpusEditor(CorpusDbContext context, TimeProvider clock)
{
    private readonly NodeRepository nodes = new(context, clock);
    private readonly TemplateRepository templates = new(context, clock);
    private readonly PersonRepository people = new(context, clock);
    private readonly MeetingLinkRepository links = new(context, clock);
    private readonly SpeakerAssignmentRepository assignments = new(context, clock);
    private readonly TerminologyRepository terminology = new(context, clock);
    private readonly MeetingRepository meetings = new(context, clock);

    public TestCorpusEditor(CorpusDbContext context, UtcTimestamp at)
        : this(context, new FrozenClock(at))
    {
    }

    public Node Root(NodeKind kind, string name) => nodes.Root(kind, name);

    public Node Under(Node parent, NodeKind kind, string name) => nodes.Under(parent, kind, name);

    public Node? Rename(Node node, string name) => nodes.Rename(node, name);

    public MeetingTemplate Keep(string name, MeetingFiling filing) => templates.Keep(name, filing);

    public MeetingTemplate? Rename(MeetingTemplate kept, string name) => templates.Rename(kept, name);

    public void Discard(MeetingTemplate kept) => templates.Discard(kept);

    public Person? Me() => people.Me();

    public Person SetMe(string displayName) => people.SetMe(displayName);

    public Person Add(string displayName) => people.Add(displayName);

    public Person? Rename(Person person, string displayName) => people.Rename(person, displayName);

    public Affiliation Join(Person person, Node organization, UtcTimestamp? from = null) =>
        people.Join(person, organization, from);

    public MeetingNode Link(Guid meetingId, Node node, MeetingNodeRole role) => links.Link(meetingId, node, role);

    public void Unlink(Guid meetingId, Node node, MeetingNodeRole role) => links.Unlink(meetingId, node, role);

    public MeetingPerson Name(Guid meetingId, Person person, MeetingPersonRole role) =>
        links.Name(meetingId, person, role);

    public void Unname(Guid meetingId, Person person, MeetingPersonRole role) => links.Unname(meetingId, person, role);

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
        Node? under = null,
        Guid? meetingId = null) =>
        terminology.Correct(wrongText, correctText, matchMode, under, meetingId);

    public void Drop(TerminologyCorrection correction) => terminology.Drop(correction);

    public void ShowSummary(Guid meetingId, Guid extractionRunId) => meetings.ShowSummary(meetingId, extractionRunId);

    public void Rename(Meeting meeting, string? title) => meetings.Rename(meeting, title);
}
