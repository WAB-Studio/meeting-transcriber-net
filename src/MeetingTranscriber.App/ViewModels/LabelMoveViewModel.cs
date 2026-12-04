using CommunityToolkit.Mvvm.ComponentModel;

using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

// A place a label can go, shown as a row of the tree: the top, then each label one step in per level.
public sealed record LabelPlace(Guid? Id, string Path, string Name, int Depth);

// "Move to…", the keyboard's way to do what dragging a row does.
public sealed partial class LabelMoveViewModel(AppSession session, ILabelService labels) : ObservableObject
{
    private Guid? _from;

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<LabelPlace> Places { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMove))]
    public partial int Where { get; set; } = -1;

    public bool CanMove => Where >= 0 && Places[Where].Id != _from;

    public LabelPlace Chosen => Places[Where];

    // Anywhere it and what is inside it still fit three levels, other than inside itself. Where it is now
    // stays in the list, chosen to begin with, so the tree has no gaps; moving it there is not offered.
    public void Prepare(Guid label)
    {
        var paths = session.Corpus?.Folder is { } folder ? labels.All(folder).Select(use => use.Path).ToArray() : [];
        var moved = paths.First(path => path.Deepest.Id == label);
        var below = paths.Where(path => path.Holds(label)).Max(path => path.Steps.Count) - moved.Steps.Count;
        var top = "Labels_AtTheTop".GetLocalized();

        _from = moved.Deepest.ParentId;
        Title = "Labels_MoveThis".GetLocalized(moved.Deepest.Name);
        Places =
        [
            new LabelPlace(null, top, top, 0),
            .. paths
                .Where(path => !path.Holds(label) && path.Steps.Count + below <= Label.MaxDepth)
                .Select(path => new LabelPlace(path.Deepest.Id, DisplayFormatter.Inside([.. path.Names]), path.Deepest.Name, path.Steps.Count)),
        ];
        Where = Places.Select(place => place.Id).ToList().IndexOf(_from);
    }
}
