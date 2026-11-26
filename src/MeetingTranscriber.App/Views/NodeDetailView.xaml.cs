using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace MeetingTranscriber.App.Views;

public sealed partial class NodeDetailView : UserControl
{
    private const int HowMuchOfANodesStoryIsRead = 500;

    private CorpusFolder? _corpus;
    private UiLanguage _language;
    private Guid? _node;
    private readonly ScreenStatus _status = new();

    public event EventHandler? Left;

    public event EventHandler<Guid>? MeetingChosen;

    public NodeDetailView() => InitializeComponent();

    public bool IsShowingANode => _node is not null;

    public void Open(CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The node screen already has a corpus.");
        }

        _corpus = corpus;
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();

        if (_node is { } node)
        {
            Draw(node);
        }
    }

    public void Show(Guid node)
    {
        _node = node;
        Draw(node);
    }

    public void Close()
    {
        _node = null;
        _status.Nothing();
        StatusText.Text = string.Empty;
        ThePath.Children.Clear();
        TheStory.Children.Clear();
        CountText.Text = string.Empty;
    }

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException(
            "The node screen was never given a corpus, so it has no nodes to read.");

    private Style Chrome(string named) => (Style)Root.Resources[named];

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private void Draw(Guid node)
    {
        _status.Nothing();

        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
            Render(null, [], hasMore: false);
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            var path = new MeetingClassifying(context, TimeProvider.System).PathTo(node);
            var said = CorpusStatements.Under(context, node, HowMuchOfANodesStoryIsRead + 1);
            var (meetings, hasMore) = WholeMeetings(said);

            Render(path, meetings, hasMore);
        }
        catch (ClassificationException gone)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            Render(null, [], hasMore: false);
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
            Render(null, [], hasMore: false);
        }
    }

    private void Render(NodePath? read, IReadOnlyList<IReadOnlyList<Statement>> meetings, bool hasMore)
    {
        StatusText.Text = _status.In(_language);
        ThePath.Children.Clear();
        TheStory.Children.Clear();

        if (read is not { } path)
        {
            CountText.Text = string.Empty;
            return;
        }

        DrawThePath(path);

        CountText.Text = meetings.Count.ToString(UiLanguages.Culture(_language));

        if (meetings.Count == 0)
        {
            TheStory.Children.Add(new TextBlock
            {
                Text = In(hasMore ? UiTexts.ThereIsMoreThanThisScreenShows : UiTexts.NothingHasBeenSaidAboutThisYet),
                Style = Chrome("NothingSaidYet"),
            });

            return;
        }

        foreach (var meeting in meetings)
        {
            TheStory.Children.Add(MeetingCard(meeting));
        }

        if (hasMore)
        {
            TheStory.Children.Add(new TextBlock
            {
                Text = In(UiTexts.ThereIsMoreThanThisScreenShows),
                Style = Chrome("ThereIsMore"),
            });
        }
    }

    private void DrawThePath(NodePath path)
    {
        for (var index = 0; index < path.Nodes.Count; index++)
        {
            var here = path.Nodes[index];

            if (index == path.Nodes.Count - 1)
            {
                ThePath.Children.Add(new Border
                {
                    Style = Chrome("LastNode"),
                    Child = new TextBlock { Text = here.Name, Style = Chrome("PathPillSays") },
                });

                continue;
            }

            var node = here.Id;
            var pill = new Button
            {
                Style = Chrome("PathNode"),
                Content = new TextBlock { Text = here.Name, Style = Chrome("PathPillSays") },
            };

            pill.Click += (_, _) => Show(node);
            ThePath.Children.Add(pill);
        }
    }

    private static (IReadOnlyList<IReadOnlyList<Statement>> Meetings, bool HasMore) WholeMeetings(
        IReadOnlyList<Statement> said)
    {
        var hasMore = said.Count > HowMuchOfANodesStoryIsRead;

        var runs = said
            .Take(HowMuchOfANodesStoryIsRead)
            .GroupBy(statement => statement.MeetingId)
            .Select(run => (IReadOnlyList<Statement>)[.. run])
            .ToList();

        if (hasMore && runs.Count > 0 && said[HowMuchOfANodesStoryIsRead].MeetingId == runs[^1][0].MeetingId)
        {
            runs.RemoveAt(runs.Count - 1);
        }

        return (runs, hasMore);
    }

    private UIElement MeetingCard(IReadOnlyList<Statement> meeting)
    {
        var first = meeting[0];
        var named = !string.IsNullOrWhiteSpace(first.Title);
        var meetingId = first.MeetingId;

        var heading = new Button
        {
            Style = Chrome("MeetingHeadingButton"),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = named ? first.Title : In(UiTexts.AMeetingNobodyHasNamed),
                        Style = Chrome("MeetingHeadingText"),
                    },
                    new TextBlock
                    {
                        Text = DisplayFormatter.At(first.StartedAt),
                        Style = Chrome("MeetingDateText"),
                    },
                },
            },
        };

        heading.Click += (_, _) => MeetingChosen?.Invoke(this, meetingId);

        var inside = new StackPanel { Spacing = 12 };
        inside.Children.Add(heading);

        foreach (var statement in meeting)
        {
            inside.Children.Add(OneStatement(statement));
        }

        return new Border { Style = Chrome("NodeCard"), Child = inside };
    }

    private UIElement OneStatement(Statement statement)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var bullet = new Ellipse
        {
            Style = Bullet(statement.Kind),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(bullet, 0);
        row.Children.Add(bullet);

        var said = new TextBlock { Text = statement.Says, Style = Chrome("Said") };
        Grid.SetColumn(said, 1);
        row.Children.Add(said);

        var at = new TextBlock
        {
            Text = DisplayFormatter.Long(statement.At),
            Style = Chrome("SaidAt"),
            VerticalAlignment = VerticalAlignment.Top,
        };
        Grid.SetColumn(at, 2);
        row.Children.Add(at);

        return row;
    }

    private Style Bullet(LeftKind kind) => kind switch
    {
        LeftKind.Decision => Chrome("BulletDecision"),
        LeftKind.Action => Chrome("BulletAction"),
        LeftKind.Question => Chrome("BulletQuestion"),
        _ => throw new InvalidOperationException($"This screen has no bullet for the section '{kind}'."),
    };

    public void GoBack() => Left?.Invoke(this, EventArgs.Empty);
}
