using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed record LabelStep(string Name, bool IsLast, IRelayCommand Open)
{
    public bool IsLink => !IsLast;
}

public sealed record LabelMeetingRow(string Title, bool IsNamed, string When, string Labels, IRelayCommand Open)
{
    public bool IsUnnamed => !IsNamed;
}

// A label's page: a project's path and the meetings under it or under any project inside it, or a type's
// name and the meetings of that type, oldest first.
public sealed partial class LabelViewModel(AppSession session, ILabelService labels, INavigationService navigation)
    : ObservableObject, INavigationAware
{
    private Guid? _label;

    public ObservableCollection<LabelStep> Path { get; } = [];

    public ObservableCollection<LabelMeetingRow> Meetings { get; } = [];

    [ObservableProperty]
    public partial string? Count { get; private set; }

    [ObservableProperty]
    public partial bool IsAType { get; private set; }

    [ObservableProperty]
    public partial string Unreadable { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public void OnNavigatedTo(object? parameter)
    {
        _label = (Guid)parameter!;
        Refresh();
    }

    private void Refresh()
    {
        Path.Clear();
        Meetings.Clear();
        Unreadable = string.Empty;
        Count = null;
        IsEmpty = false;

        if (session.Corpus?.Folder is not { } folder)
        {
            Unreadable = "Common_TheCorpusCouldNotBeOpened".GetLocalized(session.Corpus?.Path);
            return;
        }

        LabelPage page;
        try
        {
            page = labels.Page(folder, _label!.Value);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            Unreadable = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
            return;
        }

        IsAType = page.IsAType;
        var steps = page.Path;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index].Id;
            Path.Add(new LabelStep(steps[index].Name, index == steps.Count - 1, new RelayCommand(() =>
            {
                _label = step;
                Refresh();
            })));
        }

        foreach (var (meeting, under, types) in page.Meetings)
        {
            var id = meeting.Id;
            Meetings.Add(new LabelMeetingRow(
                string.IsNullOrWhiteSpace(meeting.Title) ? "Common_AMeetingNobodyHasNamed".GetLocalized() : meeting.Title,
                !string.IsNullOrWhiteSpace(meeting.Title),
                DisplayFormatter.When(meeting),
                string.Join("   ", under.Select(path => DisplayFormatter.Inside([.. path.Names])).Concat(types)),
                new RelayCommand(() => navigation.NavigateTo<MeetingDetailViewModel>(id))));
        }

        Count = Meetings.Count.ToString(CultureInfo.CurrentCulture);
        IsEmpty = Meetings.Count == 0;
    }
}
