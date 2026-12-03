using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed record NodeStep(string Name, bool IsLast, IRelayCommand Open)
{
    public bool IsLink => !IsLast;
}

public sealed record NodeStatement(InsightKind Kind, string Says, string At);

public sealed record NodeMeeting(string Heading, string StartedAt, IReadOnlyList<NodeStatement> Statements, IRelayCommand Open);

public sealed partial class NodeDetailViewModel(AppSession session, INodeDetailService reading, INavigationService navigation) : ObservableObject, INavigationAware
{
    private const int MostStatementsRead = 500;

    private Guid? _node;

    public ObservableCollection<NodeStep> Path { get; } = [];

    public ObservableCollection<NodeMeeting> Meetings { get; } = [];

    [ObservableProperty]
    public partial string? Count { get; private set; }

    [ObservableProperty]
    public partial string Unreadable { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    public void OnNavigatedTo(object? parameter)
    {
        _node = (Guid)parameter!;
        Refresh();
    }

    public void OnNavigatedFrom(bool goingBack)
    {
        _node = null;
        Clear();
    }

    private void Refresh()
    {
        Clear();

        if (_node is not { } node)
        {
            return;
        }

        if (session.Corpus?.Folder is not { } folder)
        {
            Unreadable = "Common_TheCorpusCouldNotBeOpened".GetLocalized(session.Corpus?.Path);
            return;
        }

        try
        {
            var read = reading.Read(folder, node, MostStatementsRead + 1);
            var path = read.Path.Nodes;
            var said = read.Said;
            var meetings = said.Take(MostStatementsRead).GroupBy(statement => statement.MeetingId).ToList();

            HasMore = said.Count > MostStatementsRead;

            if (HasMore && meetings.Count > 0 && said[MostStatementsRead].MeetingId == meetings[^1].Key)
            {
                meetings.RemoveAt(meetings.Count - 1);
            }

            for (var index = 0; index < path.Count; index++)
            {
                var step = path[index].Id;
                Path.Add(new NodeStep(path[index].Name, index == path.Count - 1, new RelayCommand(() =>
                {
                    _node = step;
                    Refresh();
                })));
            }

            foreach (var meeting in meetings)
            {
                Meetings.Add(Card([.. meeting]));
            }

            Count = meetings.Count.ToString(CultureInfo.CurrentCulture);
            IsEmpty = meetings.Count == 0 && !HasMore;
        }
        catch (ClassificationException)
        {
            Unreadable = "Common_ThatIsNoLongerHowItWas".GetLocalized();
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            Unreadable = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
        }
    }

    private NodeMeeting Card(IReadOnlyList<Statement> meeting)
    {
        var first = meeting[0];

        return new NodeMeeting(
            string.IsNullOrWhiteSpace(first.Title) ? "Common_AMeetingNobodyHasNamed".GetLocalized() : first.Title,
            DisplayFormatter.At(first.StartedAt),
            [.. meeting.Select(statement => new NodeStatement(statement.Kind, statement.Says, DisplayFormatter.Long(statement.At)))],
            new RelayCommand(() => navigation.NavigateTo<MeetingDetailViewModel>(first.MeetingId)));
    }

    private void Clear()
    {
        Path.Clear();
        Meetings.Clear();
        Unreadable = string.Empty;
        Count = null;
        IsEmpty = false;
        HasMore = false;
    }
}
