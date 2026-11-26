using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.App.Services;

public sealed class MeetingClassificationService(TimeProvider clock) : IMeetingClassificationService
{
    public MeetingClassification Read(DirectoryInfo root, Guid meeting)
    {
        using var context = CorpusDatabase.Open(root);
        return new MeetingClassificationRepository(context, clock).Of(meeting);
    }

    public void Save(DirectoryInfo root, Guid meeting, MeetingFiling filing)
    {
        using var context = CorpusDatabase.Open(root);
        new MeetingClassificationRepository(context, clock).Save(meeting, filing);
    }

    public bool HasUnnamedVoices(DirectoryInfo root, Guid meeting)
    {
        using var context = CorpusDatabase.Open(root);
        return new MeetingSpeakerRepository(context, clock).Heard(meeting).Voices.Any(voice => voice.PersonId is null && !voice.SettledByTheRecording);
    }

    public Guid Keep(DirectoryInfo root, string name, MeetingFiling filing) => Write(root, human => human.Keep(name, filing).Id);

    public bool RenameKept(DirectoryInfo root, MeetingTemplate kept, string name) => Write(root, human => human.Rename(kept, name) is not null);

    public void Discard(DirectoryInfo root, MeetingTemplate kept) => Write(root, human =>
    {
        human.Discard(kept);
        return true;
    });

    public Guid AddNode(DirectoryInfo root, Node? parent, NodeKind kind, string name) =>
        Write(root, human => (parent is null ? human.Root(kind, name) : human.Under(parent, kind, name)).Id);

    public bool RenameNode(DirectoryInfo root, Node node, string name) => Write(root, human => human.Rename(node, name) is not null);

    private T Write<T>(DirectoryInfo root, Func<CorpusEditor, T> write)
    {
        using var context = CorpusDatabase.Open(root);
        return write(new CorpusEditor(context, clock));
    }
}
