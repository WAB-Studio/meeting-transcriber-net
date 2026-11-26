using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Templates;
using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.App.Services;

public interface IMeetingClassificationService
{
    MeetingClassification Read(DirectoryInfo root, Guid meeting);

    void Save(DirectoryInfo root, Guid meeting, MeetingFiling filing);

    bool HasUnnamedVoices(DirectoryInfo root, Guid meeting);

    Guid Keep(DirectoryInfo root, string name, MeetingFiling filing);

    bool RenameKept(DirectoryInfo root, MeetingTemplate kept, string name);

    void Discard(DirectoryInfo root, MeetingTemplate kept);

    Guid AddNode(DirectoryInfo root, Node? parent, NodeKind kind, string name);

    bool RenameNode(DirectoryInfo root, Node node, string name);
}
