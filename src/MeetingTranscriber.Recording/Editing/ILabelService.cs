using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.Recording.Editing;

public interface ILabelService
{
    IReadOnlyList<LabelUse> All(DirectoryInfo root);

    IReadOnlyList<Guid> Of(DirectoryInfo root, Labelled holder);

    void Label(DirectoryInfo root, Labelled holder, IReadOnlyCollection<Guid> labels);

    Guid Create(DirectoryInfo root, Guid? parent, string name);

    void Rename(DirectoryInfo root, Guid label, string name);

    void Move(DirectoryInfo root, Guid label, Guid? parent);

    LabelReach Reach(DirectoryInfo root, Guid label);

    void Delete(DirectoryInfo root, Guid label);

    LabelPage Page(DirectoryInfo root, Guid label);
}
