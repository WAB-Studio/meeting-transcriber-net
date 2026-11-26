using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Templates;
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

    public Guid Keep(DirectoryInfo root, string name, MeetingFiling filing) =>
        Write(root, context => new TemplateRepository(context, clock).Keep(name, filing).Id);

    public bool RenameKept(DirectoryInfo root, MeetingTemplate kept, string name) =>
        Write(root, context => new TemplateRepository(context, clock).Rename(kept, name) is not null);

    public void Discard(DirectoryInfo root, MeetingTemplate kept) => Write(root, context =>
    {
        new TemplateRepository(context, clock).Discard(kept);
        return true;
    });

    public Guid AddNode(DirectoryInfo root, Node? parent, NodeKind kind, string name) => Write(root, context =>
    {
        var nodes = new NodeRepository(context, clock);
        return (parent is null ? nodes.Root(kind, name) : nodes.Under(parent, kind, name)).Id;
    });

    public bool RenameNode(DirectoryInfo root, Node node, string name) =>
        Write(root, context => new NodeRepository(context, clock).Rename(node, name) is not null);

    private static T Write<T>(DirectoryInfo root, Func<CorpusDbContext, T> write)
    {
        using var context = CorpusDatabase.Open(root);
        return write(context);
    }
}
