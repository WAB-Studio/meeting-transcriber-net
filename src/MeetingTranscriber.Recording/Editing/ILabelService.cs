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

    IReadOnlyList<TypeUse> Types(DirectoryInfo root);

    IReadOnlyList<Guid> TypesOf(DirectoryInfo root, Guid meeting);

    void SetTypes(DirectoryInfo root, Guid meeting, IReadOnlyCollection<Guid> types);

    Guid CreateType(DirectoryInfo root, string name);

    void RenameType(DirectoryInfo root, Guid type, string name);

    void DeleteType(DirectoryInfo root, Guid type);
}
