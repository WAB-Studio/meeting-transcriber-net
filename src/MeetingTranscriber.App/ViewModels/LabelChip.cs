using CommunityToolkit.Mvvm.Input;

namespace MeetingTranscriber.App.ViewModels;

// A label shown with its whole path. Remove is there where it can be taken off; a learned one is a
// person's label that follows from their meetings, so it only comes off with those.
public sealed record LabelChip(Guid Label, string Path, IRelayCommand Open, IRelayCommand? Remove = null, bool IsLearned = false)
{
    public string OpenId => $"label-chip-{Label}";

    public bool IsRemovable => Remove is not null;

    public string RemoveName => "Labels_TakeOff".GetLocalized(Path);

    public string Says => IsLearned ? "People_LearnedFromTheirMeetings".GetLocalized(Path) : Path;
}
