using CommunityToolkit.Mvvm.Input;

namespace MeetingTranscriber.App.ViewModels;

// A label shown with its whole path. Remove is there where it can be taken off.
public sealed record LabelChip(Guid Label, string Path, IRelayCommand Open, IRelayCommand? Remove = null)
{
    public string OpenId => $"label-chip-{Label}";

    public string RemoveName => "Labels_TakeOff".GetLocalized(Path);
}
