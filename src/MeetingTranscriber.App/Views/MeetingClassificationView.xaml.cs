using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

using Windows.Foundation;
using Windows.System;

using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace MeetingTranscriber.App.Views;

public sealed partial class MeetingClassificationView : UserControl
{
    private const double HowThickAGlyphIs = 2.4;

    private const double HowWideAGlyphIs = 11;

    private const double HowWideAPlaceNameIs = 110;

    private readonly HashSet<(MeetingNodeRole Role, int Row)> _deeper = [];

    private CorpusFolder? _corpus;

    private UiLanguage _language;

    private Guid? _meeting;

    private MeetingAsClassified? _read;

    private MeetingFiling _chosen = MeetingFiling.Nothing;

    private readonly ScreenStatus _status = new();

    private bool _drawing;

    private AFieldOnAPill? _naming;

    private Guid? _keptChosen;

    private bool _correctingKept;

    public MeetingClassificationView() => InitializeComponent();

    public event EventHandler<Guid>? Filed;

    public event EventHandler? Left;

    public bool IsOpen => _meeting is not null;

    public void Open(CorpusFolder corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        if (_corpus is not null)
        {
            throw new InvalidOperationException("The classification screen already has a corpus.");
        }

        _corpus = corpus;
    }

    public void ReadIn(UiLanguage language)
    {
        _language = language;
        Bindings.Update();

        if (_meeting is not null)
        {
            Render();
        }
    }

    public void Show(Guid meetingId)
    {
        _meeting = meetingId;
        Draw(theDraftToo: true);
    }

    public void Close()
    {
        _meeting = null;
        _read = null;
        _status.Nothing();
        _chosen = MeetingFiling.Nothing;
        _deeper.Clear();
        _naming = null;
        _keptChosen = null;
        _correctingKept = false;
        TheKeptNameIs(string.Empty);
        RememberButton.IsEnabled = false;
        CorrectKeptNameButton.Visibility = Visibility.Collapsed;
        DiscardKeptButton.Visibility = Visibility.Collapsed;

        TheShapes.Children.Clear();
        Columns.Children.Clear();
        Columns.ColumnDefinitions.Clear();
        Who.Children.Clear();
        WhichMeetingText.Text = string.Empty;
        ShapeDescription.Text = string.Empty;
        StatusText.Text = string.Empty;
        StatusText.Visibility = Visibility.Collapsed;
    }

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    private static UiText Named(MeetingShape shape) => shape switch
    {
        MeetingShape.Class => UiTexts.TheShapeClass,
        MeetingShape.CasualCatchUp => UiTexts.TheShapeCasualCatchUp,
        MeetingShape.InterviewAsCandidate => UiTexts.TheShapeInterviewAsCandidate,
        MeetingShape.InterviewAsInterviewer => UiTexts.TheShapeInterviewAsInterviewer,
        MeetingShape.TwoProjects => UiTexts.TheShapeTwoProjects,
        MeetingShape.SellingToAClient => UiTexts.TheShapeSellingToAClient,
        MeetingShape.TeamMeeting => UiTexts.TheShapeTeamMeeting,
        MeetingShape.Conference => UiTexts.TheShapeConference,
        MeetingShape.BetweenTwoCompanies => UiTexts.TheShapeBetweenTwoCompanies,
        MeetingShape.HumanResources => UiTexts.TheShapeHumanResources,
        MeetingShape.RecurringOneToOne => UiTexts.TheShapeRecurringOneToOne,
        MeetingShape.Daily => UiTexts.TheShapeDaily,
        MeetingShape.AfterSalesSupport => UiTexts.TheShapeAfterSalesSupport,
        MeetingShape.FilledByHand => UiTexts.TheShapeFilledByHand,
        _ => throw new InvalidOperationException($"This screen has no name for the shape '{shape}'."),
    };

    private string WhatTheChipSays(MeetingShape shape)
    {
        var opens = MeetingShapes.Opens(shape);
        var names = MeetingShapes.Names(shape);
        var generic = MeetingShapes.Names(null).Levels;
        var parts = new List<string> { In(Described(shape)) };

        foreach (var role in Enum.GetValues<MeetingNodeRole>())
        {
            var levels = names.Levels.TryGetValue(role, out var named) ? named : generic[role];

            for (var path = 0; path < opens.Paths(role); path++)
            {
                parts.Add(string.Join(" › ", levels.Select(level => In(Named(level)))));
            }
        }

        parts.AddRange(names.Somebody.Select(place => In(Named(place))));
        return string.Join(" · ", parts);
    }

    private static UiText Described(MeetingShape meeting) => meeting switch
    {
        MeetingShape.Class => UiTexts.DescribesClass,
        MeetingShape.CasualCatchUp => UiTexts.DescribesCasualCatchUp,
        MeetingShape.InterviewAsCandidate => UiTexts.DescribesInterviewAsCandidate,
        MeetingShape.InterviewAsInterviewer => UiTexts.DescribesInterviewAsInterviewer,
        MeetingShape.TwoProjects => UiTexts.DescribesTwoProjects,
        MeetingShape.SellingToAClient => UiTexts.DescribesSellingToAClient,
        MeetingShape.TeamMeeting => UiTexts.DescribesTeamMeeting,
        MeetingShape.Conference => UiTexts.DescribesConference,
        MeetingShape.BetweenTwoCompanies => UiTexts.DescribesBetweenTwoCompanies,
        MeetingShape.HumanResources => UiTexts.DescribesHumanResources,
        MeetingShape.RecurringOneToOne => UiTexts.DescribesRecurringOneToOne,
        MeetingShape.Daily => UiTexts.DescribesDaily,
        MeetingShape.AfterSalesSupport => UiTexts.DescribesAfterSalesSupport,
        MeetingShape.FilledByHand => UiTexts.DescribesFilledByHand,
        _ => throw new InvalidOperationException($"This screen has no description for the shape '{meeting}'."),
    };

    private static UiText Named(PlaceName place) => place switch
    {
        PlaceName.Organization => UiTexts.Organization,
        PlaceName.Project => UiTexts.PlaceProject,
        PlaceName.Topic => UiTexts.PlaceTopic,
        PlaceName.Person => UiTexts.AboutThisPerson,
        PlaceName.University => UiTexts.PlaceUniversity,
        PlaceName.Course => UiTexts.PlaceCourse,
        PlaceName.Teacher => UiTexts.PlaceTeacher,
        PlaceName.Company => UiTexts.PlaceCompany,
        PlaceName.Interviewer => UiTexts.PlaceInterviewer,
        PlaceName.Candidate => UiTexts.PlaceCandidate,
        PlaceName.Client => UiTexts.PlaceClient,
        PlaceName.Contact => UiTexts.PlaceContact,
        PlaceName.Organizer => UiTexts.PlaceOrganizer,
        PlaceName.Conference => UiTexts.TheShapeConference,
        PlaceName.Team => UiTexts.PlaceTeam,
        PlaceName.Case => UiTexts.PlaceCase,
        PlaceName.OtherOrganization => UiTexts.PlaceOtherOrganization,
        _ => throw new InvalidOperationException($"This screen has no word for the place '{place}'."),
    };

    private UiText Heading(MeetingNodeRole role) => role switch
    {
        MeetingNodeRole.WorkOf => Named(NameAt(role, 0)),
        MeetingNodeRole.Counterpart => Named(NameAt(role, 0)),
        MeetingNodeRole.About => UiTexts.ItIsAbout,
        _ => throw new InvalidOperationException($"This screen has no heading for the role '{role}'."),
    };

    private PlaceName NameAt(MeetingNodeRole role, int level)
    {
        if (MeetingShapes.Names(_chosen.Shape).Levels.TryGetValue(role, out var named) && level < named.Count)
        {
            return named[level];
        }

        var generic = MeetingShapes.Names(null).Levels[role];
        return generic[Math.Min(level, generic.Count - 1)];
    }

    private PlaceName NameForSomebodyAt(int slot)
    {
        var named = MeetingShapes.Names(_chosen.Shape).Somebody;
        return slot < named.Count ? named[slot] : PlaceName.Person;
    }

    private static UiText Badge(MeetingPersonRole named) => named switch
    {
        MeetingPersonRole.Attended => UiTexts.TheyWereThere,
        MeetingPersonRole.Subject => UiTexts.TheMeetingIsAboutThisPerson,
        _ => throw new InvalidOperationException($"This screen has no badge for the role '{named}'."),
    };

    private Path Glyph(params Point[][] strokes)
    {
        var drawing = new PathGeometry();

        foreach (var run in strokes)
        {
            var stroke = new PathFigure { StartPoint = run[0], IsClosed = false, IsFilled = false };

            foreach (var point in run.Skip(1))
            {
                stroke.Segments.Add(new LineSegment { Point = point });
            }

            drawing.Figures.Add(stroke);
        }

        return new Path
        {
            Data = drawing,
            Style = Chrome("AGlyph"),
            StrokeThickness = HowThickAGlyphIs,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.Uniform,
            Width = HowWideAGlyphIs,
            Height = HowWideAGlyphIs,
            IsHitTestVisible = false,
        };
    }

    private Path Chevron() =>
        Glyph([new Point(9, 5), new Point(16, 12), new Point(9, 19)]);

    private CorpusFolder Corpus() => _corpus
        ?? throw new InvalidOperationException(
            "The classification screen was never given a corpus, so it has no meeting to file.");

    private Style Chrome(string named) => (Style)Root.Resources[named];

    private void Draw(bool theDraftToo)
    {
        _read = null;
        _status.Nothing();

        if (theDraftToo)
        {
            _chosen = MeetingFiling.Nothing;
            _deeper.Clear();
            _naming = null;
            _keptChosen = null;
            _correctingKept = false;
            TheKeptNameIs(string.Empty);
        }

        if (_meeting is not { } meetingId)
        {
            Render();
            return;
        }

        if (Corpus().Folder is not { } folder)
        {
            _status.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
        }
        else
        {
            try
            {
                using var context = CorpusDatabase.Open(folder);
                _read = new MeetingClassifying(context, TimeProvider.System).Of(meetingId);
            }
            catch (MeetingStageException gone)
            {
                _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                _status.Says(UiTexts.ThatDidNotGoThrough, unreadable.Message);
            }
        }

        if (theDraftToo && _read is { } read)
        {
            _chosen = read.Chosen;
        }

        Render();
    }

    private void Changed()
    {
        _status.Nothing();
        Render();
    }

    private void Render()
    {
        _drawing = true;

        try
        {
            TheShapes.Children.Clear();
            Columns.Children.Clear();
            Columns.ColumnDefinitions.Clear();
            Who.Children.Clear();

            ShowTheStatus();

            if (_read is not { } read)
            {
                WhichMeetingText.Text = string.Empty;
                ShapeDescription.Text = string.Empty;
                SaveButton.IsEnabled = false;
                UnclassifyButton.IsEnabled = false;
                RememberButton.IsEnabled = false;
                CorrectKeptNameButton.Visibility = Visibility.Collapsed;
                DiscardKeptButton.Visibility = Visibility.Collapsed;
                KeepingIt.Visibility = Visibility.Collapsed;
                _correctingKept = false;
                return;
            }

            SaveButton.IsEnabled = true;
            UnclassifyButton.IsEnabled = true;
            WhichMeetingText.Text = DisplayFormatter.Which(read.Meeting);

            TheShapesOnOffer();
            ShapeDescription.Text = _chosen.Shape is { } lit ? WhatTheChipSays(lit) : string.Empty;
            TheKeptOnOffer(read);
            TheLine(read);
            TheColumns(read);
            ThePeople(read);
        }
        finally
        {
            _drawing = false;
        }
    }

    private void TheShapesOnOffer()
    {
        foreach (var shape in Enum.GetValues<MeetingShape>())
        {
            var chip = new Button { Content = In(Named(shape)), Style = HowAChipIsDrawn(shape) };

            ToolTipService.SetToolTip(chip, In(Described(shape)));

            chip.Click += (_, _) => ChooseTheShape(shape);
            TheShapes.Children.Add(chip);
        }
    }

    private void TheKeptOnOffer(MeetingAsClassified read)
    {
        foreach (var kept in read.Kept)
        {
            var lit = _keptChosen == kept.Template.Id;
            var chip = new Button
            {
                Content = kept.Template.Name,
                Style = lit ? Chrome("ChipChosen") : Chrome("Chip"),
            };

            chip.Click += (_, _) => ChooseTheKept(kept);
            TheShapes.Children.Add(chip);
        }
    }

    private void ChooseTheKept(KeptClassification kept)
    {
        _chosen = _chosen.FilledFrom(kept.Fills);
        _keptChosen = kept.Template.Id;
        _correctingKept = false;
        TheKeptNameIs(kept.Template.Name);
        _deeper.Clear();
        _naming = null;
        Changed();
    }

    private void TheLine(MeetingAsClassified read)
    {
        var lit = LitKept(read);
        if (lit is null)
        {
            _keptChosen = null;
        }

        KeepingIt.Visibility = lit is not null || _chosen.Shape is MeetingShape.FilledByHand
            ? Visibility.Visible
            : Visibility.Collapsed;

        var visible = lit is null ? Visibility.Collapsed : Visibility.Visible;
        CorrectKeptNameButton.Visibility = visible;
        DiscardKeptButton.Visibility = visible;
        RememberButton.IsEnabled = CanRemember();
    }

    private void Unlit()
    {
        _keptChosen = null;
        _correctingKept = false;
        TheKeptNameIs(string.Empty);
    }

    private KeptClassification? LitKept(MeetingAsClassified? read) =>
        read?.Kept.FirstOrDefault(kept => kept.Template.Id == _keptChosen);

    private bool CanRemember() =>
        !_correctingKept
        && !string.IsNullOrWhiteSpace(KeptNameBox.Text)
        && (_chosen.Links.Count > 0 || _chosen.Named.Count > 0);

    private void TheKeptNameIs(string name)
    {
        var was = _drawing;
        _drawing = true;

        try
        {
            KeptNameBox.Text = name;
        }
        finally
        {
            _drawing = was;
        }
    }

    private void TheLineWrote(TextLine? instead)
    {
        if (instead is { } refused)
        {
            _status.Says(refused);
            Render();
            return;
        }

        _correctingKept = false;
        TheKeptNameIs(string.Empty);
        Draw(theDraftToo: false);
    }

    private void OnRemember(object sender, RoutedEventArgs e) => Remember();

    private void Remember()
    {
        if (_drawing || !CanRemember())
        {
            return;
        }

        var name = KeptNameBox.Text.Trim();
        var filing = _chosen;

        var instead = InTheCorpus(
            human => (human.Keep(name, filing).Id, (TextLine?)null),
            out var made);

        if (instead is null)
        {
            _keptChosen = made;
        }

        TheLineWrote(instead);
    }

    private void OnCorrectKeptName(object sender, RoutedEventArgs e)
    {
        if (LitKept(_read) is not { } lit)
        {
            return;
        }

        _correctingKept = true;
        TheKeptNameIs(lit.Template.Name);
        Render();
        KeptNameBox.Focus(FocusState.Programmatic);
        KeptNameBox.SelectAll();
    }

    private void OnKeptNameKey(object sender, KeyRoutedEventArgs pressed)
    {
        if (_drawing)
        {
            return;
        }

        if (pressed.Key is VirtualKey.Enter)
        {
            pressed.Handled = true;

            if (_correctingKept)
            {
                CorrectTheKeptName();
            }
            else
            {
                Remember();
            }
        }
        else if (pressed.Key is VirtualKey.Escape && _correctingKept)
        {
            pressed.Handled = true;
            PutTheLineBack();
        }
    }

    private void OnKeptNameLeft(object sender, RoutedEventArgs e)
    {
        if (_drawing || !_correctingKept)
        {
            return;
        }

        PutTheLineBack();
    }

    private void OnKeptNameTyped(object sender, TextChangedEventArgs e)
    {
        if (_drawing)
        {
            return;
        }

        RememberButton.IsEnabled = CanRemember();
    }

    private void PutTheLineBack()
    {
        _correctingKept = false;
        TheKeptNameIs(LitKept(_read)?.Template.Name ?? string.Empty);
        Render();
    }

    private void CorrectTheKeptName()
    {
        var lit = LitKept(_read);
        var name = KeptNameBox.Text.Trim();

        if (lit is null || name.Length == 0)
        {
            PutTheLineBack();
            return;
        }

        TheLineWrote(InTheCorpus(human => human.Rename(lit.Template, name) is null
            ? TextLine.Says(UiTexts.ThatIsNoLongerHowItWas, lit.Template.Name)
            : null));
    }

    private void OnDiscardKept(object sender, RoutedEventArgs e)
    {
        if (LitKept(_read) is not { } lit)
        {
            return;
        }

        var instead = InTheCorpus(human =>
        {
            human.Discard(lit.Template);
            return null;
        });

        if (instead is null)
        {
            _keptChosen = null;
        }

        TheLineWrote(instead);
    }

    private Style HowAChipIsDrawn(MeetingShape shape)
    {
        if (_chosen.Shape == shape)
        {
            return Chrome("ChipChosen");
        }

        return shape is MeetingShape.FilledByHand ? Chrome("ChipFilledByHand") : Chrome("Chip");
    }

    private void ChooseTheShape(MeetingShape shape)
    {
        _chosen = _chosen.ShapedBy(shape);
        Unlit();
        _deeper.Clear();
        _naming = null;
        Changed();
    }

    private void TheColumns(MeetingAsClassified read)
    {
        var byHand = _chosen.Shape is null or MeetingShape.FilledByHand;

        foreach (var role in Enum.GetValues<MeetingNodeRole>())
        {
            var opened = role is MeetingNodeRole.WorkOf
                || (_chosen.Shape is { } lit && MeetingShapes.Opens(lit).Paths(role) > 0)
                || _chosen.Column(role).Count > 0;

            if (!opened && !byHand)
            {
                continue;
            }

            var column = new StackPanel { Spacing = 8 };

            if (!opened)
            {
                var open = new Button
                {
                    Content = In(OpenColumn(role)),
                    Style = Chrome("AnOptionalPress"),
                };

                AutomationProperties.SetAutomationId(open, $"{role}-open");
                open.Click += (_, _) => AddAPath(role);
                column.Children.Add(open);
                AddAColumn(column);
                continue;
            }

            column.Children.Add(new TextBlock
            {
                Text = In(Heading(role)),
                Style = Chrome("ColumnHeading"),
            });

            var paths = _chosen.Column(role);

            if (paths.Count == 0)
            {
                column.Children.Add(new TextBlock
                {
                    Text = In(UiTexts.NothingElse),
                    Style = Chrome("NothingHere"),
                });
            }

            for (var row = 0; row < paths.Count; row++)
            {
                column.Children.Add(APath(read, role, row, paths[row]));
            }

            var add = new Button { Content = In(UiTexts.Add), Style = Chrome("AnOptionalPress") };
            add.Click += (_, _) => AddAPath(role);
            column.Children.Add(add);

            AddAColumn(column);
        }
    }

    private void AddAColumn(StackPanel column)
    {
        Columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(column, Columns.ColumnDefinitions.Count - 1);
        Columns.Children.Add(column);
    }

    private static UiText OpenColumn(MeetingNodeRole role) => role switch
    {
        MeetingNodeRole.Counterpart => UiTexts.OpenOtherOrganization,
        MeetingNodeRole.About => UiTexts.OpenItIsAbout,
        _ => throw new InvalidOperationException($"This screen has no press that opens the column for '{role}'."),
    };

    private UIElement APath(MeetingAsClassified read, MeetingNodeRole role, int row, ChosenPath path)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };

        var levels = Math.Max(1, path.Nodes.Count + (_deeper.Contains((role, row)) ? 1 : 0));

        for (var level = 0; level < levels; level++)
        {
            if (level > 0)
            {
                line.Children.Add(Chevron());
            }

            line.Children.Add(APill(read, role, row, path, level));
        }

        if (levels == path.Nodes.Count
            && Deepest(read, path) is { } deepest
            && Node.Holds(deepest.Kind) is not null)
        {
            var deeper = new Button
            {
                Style = Chrome("AnOptionalPress"),
                Content = In(Named(NameAt(role, levels))),
            };

            AutomationProperties.SetAutomationId(deeper, $"{role}-{row}-deeper");
            deeper.Click += (_, _) => OpenOneMoreLevel(role, row);
            line.Children.Add(deeper);
        }

        return line;
    }

    private UIElement APill(MeetingAsClassified read, MeetingNodeRole role, int row, ChosenPath path, int level)
    {
        if (_naming is { } field && field.StandsIn(role, row, level))
        {
            return AName(read, role, row, path, level);
        }

        Guid? standing = level < path.Nodes.Count ? path.Nodes[level] : null;

        var parent = level > 0 && level <= path.Nodes.Count
            ? read.Tree.FirstOrDefault(node => node.Id == path.Nodes[level - 1])
            : null;

        var extras = new List<(UiText Words, Action Chose)>();
        var name = NameAt(role, level);

        if (level == 0)
        {
            extras.Add((
                UiTexts.ANewOrganization,
                () => Naming(AFieldOnAPill.ANewOne(role, row, level, NodeKind.Organization))));

            if (BelongsToNobody(name))
            {
                extras.Add((
                    UiTexts.WorkThatIsNobodysInParticular,
                    () => Naming(AFieldOnAPill.ANewOne(role, row, level, NodeKind.Initiative))));
            }
        }
        else
        {
            extras.Add((
                UiTexts.NameANewOne,
                () => Naming(AFieldOnAPill.ANewOne(
                    role, row, level, parent is { } above ? Node.Holds(above.Kind) : null))));
        }

        var pill = DropDownBuilder.Build(
            In,
            Chrome("Picker"),
            [.. WhatMayStandAt(read, role, path, level, name, standing).Select(node => (node.Id, node.Name))],
            standing,

            chosen => PutAt(role, row, level, chosen),
            extras,
            Named(name),
            In(Named(name)),
            APillAt(role, row, level),
            () => _drawing);

        if (standing is not { } here)
        {
            return pill;
        }

        return BesideIt(
            pill,
            APillAt(role, row, level),
            () => Naming(AFieldOnAPill.ACorrection(role, row, level, here)));
    }

    private StackPanel BesideIt(UIElement pill, string id, Action correct)
    {
        var press = new Button { Content = In(UiTexts.CorrectThisName), Style = Chrome("TheCorrection") };

        AutomationProperties.SetAutomationId(press, $"{id}-correct");
        press.Click += (_, _) => correct();

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            Children = { pill, press },
        };
    }

    private static string APillAt(MeetingNodeRole role, int row, int level) =>
        $"{role}-{row}-{level}";

    private static string APlaceAt(int slot) => $"who-{slot}";

    private static IReadOnlyList<Node> WhatMayStandAt(
        MeetingAsClassified read, MeetingNodeRole role, ChosenPath path, int level, PlaceName name, Guid? standing)
    {
        var holds = MeetingShapes.Holds(name);

        var under = level == 0
            ? read.Tree.Where(node => node.ParentId is null
                && (node.Kind == holds || node.Id == standing || (BelongsToNobody(name) && node.Kind is NodeKind.Initiative)))
            : level <= path.Nodes.Count
                ? read.Tree.Where(node => node.ParentId == path.Nodes[level - 1])
                : [];

        return
        [
            .. under
                .OrderByDescending(node => read.NodesUsed.GetValueOrDefault((node.Id, role)))
                .ThenBy(node => node.Name, StringComparer.Ordinal),
        ];
    }

    private static bool BelongsToNobody(PlaceName name) =>
        name is PlaceName.Organization or PlaceName.OtherOrganization;

    private static Node? Deepest(MeetingAsClassified read, ChosenPath path) =>
        path.Deepest is { } node ? read.Tree.FirstOrDefault(found => found.Id == node) : null;

    private void AddAPath(MeetingNodeRole role)
    {
        _chosen = _chosen.With(role, [.. _chosen.Column(role), ChosenPath.Empty]);
        Changed();
    }

    private void OpenOneMoreLevel(MeetingNodeRole role, int row)
    {
        _deeper.Add((role, row));
        Changed();
    }

    private void PutAt(MeetingNodeRole role, int row, int level, Guid? node)
    {
        var paths = _chosen.Column(role).ToList();
        var kept = paths[row].Nodes.Take(level).ToList();

        if (node is { } chosen)
        {
            kept.Add(chosen);
        }

        paths[row] = new ChosenPath(kept);

        _deeper.Remove((role, row));
        _naming = null;
        _chosen = _chosen.With(role, paths);
        Changed();
    }

    private TextLine? InTheCorpus<T>(Func<HumanLayer, (T Made, TextLine? Instead)> write, out T made)
    {
        made = default!;

        if (Corpus().Folder is not { } folder)
        {
            return TextLine.Says(UiTexts.TheCorpusCouldNotBeOpened, Corpus().Path);
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            using var writing = context.Database.BeginTransaction();

            var wrote = write(new HumanLayer(context, TimeProvider.System));

            if (wrote.Instead is { } instead)
            {
                return instead;
            }

            writing.Commit();
            made = wrote.Made;
            return null;
        }

        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            return TextLine.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
        }
    }

    private TextLine? InTheCorpus(Func<HumanLayer, TextLine?> write) =>
        InTheCorpus<object?>(human => (null, write(human)), out _);

    private UIElement AName(MeetingAsClassified read, MeetingNodeRole role, int row, ChosenPath path, int level)
    {
        var kept = _naming?.Typed;
        var correcting = _naming?.Correcting;

        var wrong = correcting is { } id
            ? read.Tree.FirstOrDefault(node => node.Id == id)?.Name
            : null;

        var typing = new TextBox { Style = Chrome("Naming"), Text = kept ?? wrong ?? string.Empty };

        AutomationProperties.SetAutomationId(typing, APillAt(role, row, level));
        AutomationProperties.SetName(
            typing, In(correcting is null ? UiTexts.NameANewOne : UiTexts.CorrectThisName));

        typing.Loaded += (_, _) =>
        {
            if (_naming is not { Opened: false } opening)
            {
                return;
            }

            opening.Opened = true;
            typing.Focus(FocusState.Programmatic);

            typing.SelectAll();
        };

        typing.TextChanged += (_, _) =>
        {
            if (!_drawing && _naming is { } open && open.StandsIn(role, row, level))
            {
                open.Typed = typing.Text;
            }
        };

        typing.KeyDown += (_, pressed) =>
        {
            if (pressed.Key is VirtualKey.Enter)
            {
                pressed.Handled = true;
                NameANode(read, role, row, path, level, typing.Text);
            }
            else if (pressed.Key is VirtualKey.Escape)
            {
                pressed.Handled = true;
                NeverMind(role, row, level);
            }
        };

        var save = new Button { Content = In(UiTexts.Save), Style = Chrome("TheLinesAct") };
        AutomationProperties.SetAutomationId(save, $"{APillAt(role, row, level)}-save");
        save.Click += (_, _) => NameANode(read, role, row, path, level, typing.Text);

        var cancel = new Button { Content = In(UiTexts.Cancel), Style = Chrome("AnOptionalPress") };
        AutomationProperties.SetAutomationId(cancel, $"{APillAt(role, row, level)}-cancel");
        cancel.Click += (_, _) => NeverMind(role, row, level);

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            Children = { typing, cancel, save },
        };
    }

    private void NeverMind(MeetingNodeRole role, int row, int level)
    {
        if (_drawing || _naming is not { } field || !field.StandsIn(role, row, level))
        {
            return;
        }

        _naming = null;
        Changed();
    }

    private void Naming(AFieldOnAPill field)
    {
        _naming = field;
        Changed();
    }

    private void NameANode(
        MeetingAsClassified read,
        MeetingNodeRole role,
        int row,
        ChosenPath path,
        int level,
        string? typed)
    {
        if (_drawing || _naming is not { } field || !field.StandsIn(role, row, level))
        {
            return;
        }

        var name = (typed ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            NeverMind(role, row, level);
            return;
        }

        if (field.Correcting is { } correcting)
        {
            CorrectTheName(read, correcting, name);
            return;
        }

        var parent = level == 0 ? null : read.Tree.FirstOrDefault(node => node.Id == path.Nodes[level - 1]);

        if (field.Placed is not { } placed)
        {
            NeverMind(role, row, level);
            return;
        }

        if (InTheCorpus(
            human => (parent is null
                ? human.Root(placed, name).Id
                : human.Under(parent, placed, name).Id, (TextLine?)null),
            out var made) is { } instead)
        {
            _status.Says(instead);
            _naming = null;
            Render();
            return;
        }

        _naming = null;
        Draw(theDraftToo: false);
        PutAt(role, row, level, made);
    }

    private void CorrectTheName(MeetingAsClassified read, Guid correcting, string name)
    {
        var wrong = read.Tree.FirstOrDefault(node => node.Id == correcting);

        if (InTheCorpus(human => wrong is null || human.Rename(wrong, name) is null
                ? TextLine.Says(UiTexts.ThatIsNoLongerHowItWas, wrong?.Name ?? name)
                : null) is { } instead)
        {
            _status.Says(instead);
            _naming = null;
            Render();
            return;
        }

        _naming = null;
        Draw(theDraftToo: false);
    }

    private void ThePeople(MeetingAsClassified read)
    {
        Who.Children.Add(new TextBlock { Text = In(UiTexts.Who), Style = Chrome("ColumnHeading") });

        if (read.Me is { } me)
        {
            Who.Children.Add(TheOneUsingThis(read, me));
        }

        for (var slot = 0; slot < _chosen.Somebody.Count; slot++)
        {
            Who.Children.Add(APlaceForSomebody(read, slot, _chosen.Somebody[slot]));
        }

        var add = new Button { Content = In(UiTexts.AddSomebody), Style = Chrome("AnOptionalPress") };
        add.Click += (_, _) => AddAPlaceForSomebody();
        Who.Children.Add(add);
    }

    private UIElement TheOneUsingThis(MeetingAsClassified read, Person me)
    {
        var row = ARowOfPeople();

        var name = new Border
        {
            Style = Chrome("TheirName"),
            Child = new TextBlock { Text = me.DisplayName, Style = Chrome("TheirNameSays") },
        };

        Grid.SetColumn(name, 0);
        row.Children.Add(name);
        row.Children.Add(WhereTheyBelonged(read, me.Id));
        return row;
    }

    private UIElement APlaceForSomebody(MeetingAsClassified read, int slot, ChosenPerson person)
    {
        var row = ARowOfPeople();

        var offered = read.Everybody
            .Select(found => found.Person)
            .Where(found => found.Id != read.Me?.Id)
            .Where(found => found.Id == person.PersonId || !StandsInAnotherPlace(found.Id, slot))
            .OrderByDescending(found => read.PeopleUsed.GetValueOrDefault(found.Id))
            .ThenBy(found => found.DisplayName, StringComparer.Ordinal)
            .Select(found => (found.Id, Name: found.DisplayName))
            .ToArray();

        var extras = new List<(UiText Words, Action Chose)>
        {
            (UiTexts.NameANewOne, () => _ = AskWhoTheyAre(read, slot, correcting: null)),
        };

        Person? correctable = null;

        if (person.PersonId is { } standing && offered.Any(one => one.Id == standing))
        {
            correctable = read.Everybody.FirstOrDefault(found => found.Person.Id == standing)?.Person;
        }

        var picker = DropDownBuilder.Build(
            In,
            Chrome("Picker"),
            offered,
            person.PersonId,

            chosen => PutSomebodyIn(slot, chosen),
            extras,
            UiTexts.ChooseSomebody,
            In(UiTexts.Who),
            APlaceAt(slot),
            () => _drawing);

        FrameworkElement place = correctable is { } them
            ? BesideIt(picker, APlaceAt(slot), () => _ = AskWhoTheyAre(read, slot, them))
            : picker;

        var called = new TextBlock
        {
            Text = In(Named(NameForSomebodyAt(slot))),
            Style = Chrome("ColumnHeading"),
            MinWidth = HowWideAPlaceNameIs,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var labelled = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            Children = { called, place },
        };

        Grid.SetColumn(labelled, 0);
        row.Children.Add(labelled);

        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var pressed = new List<(Button Button, MeetingPersonRole Role)>();

        foreach (var named in Enum.GetValues<MeetingPersonRole>())
        {
            var badge = new Button { Content = In(Badge(named)) };

            badge.Click += (_, _) =>
            {
                Flip(slot, named);
                ShowTheBadges(slot, pressed);
            };

            pressed.Add((badge, named));
            badges.Children.Add(badge);
        }

        ShowTheBadges(slot, pressed);

        Grid.SetColumn(badges, 1);
        row.Children.Add(badges);

        if (person.PersonId is { } who)
        {
            row.Children.Add(WhereTheyBelonged(read, who));
        }

        return row;
    }

    private bool StandsInAnotherPlace(Guid person, int slot) => _chosen.Somebody
        .Where((_, at) => at != slot)
        .Any(place => place.PersonId == person);

    private void ShowTheBadges(int slot, IReadOnlyList<(Button Button, MeetingPersonRole Role)> badges)
    {
        var person = _chosen.Somebody[slot];

        foreach (var (button, role) in badges)
        {
            button.Style = person.Carries(role) ? Chrome("BadgeOn") : Chrome("Badge");
        }
    }

    private static Grid ARowOfPeople()
    {
        var row = new Grid { ColumnSpacing = 9 };

        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        return row;
    }

    private UIElement WhereTheyBelonged(MeetingAsClassified read, Guid person)
    {
        var belonged = read.Everybody.FirstOrDefault(found => found.Person.Id == person)?.Belonged ?? [];

        var line = new TextBlock
        {
            Text = DisplayFormatter.Beside([.. belonged.Select(Spelt)]),
            Style = Chrome("WhereTheyBelonged"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        Grid.SetColumn(line, 2);
        return line;
    }

    private string Spelt((Node Organization, UtcTimestamp? Since) spell) => spell.Since is { } since
        ? DisplayFormatter.Beside(
            spell.Organization.Name,
            UiTexts.SinceTheYear.In(_language, DisplayFormatter.Year(since)))
        : spell.Organization.Name;

    private void AddAPlaceForSomebody()
    {
        _chosen = _chosen with { Somebody = [.. _chosen.Somebody, ChosenPerson.NobodyYet] };
        Changed();
    }

    private void PutSomebodyIn(int slot, Guid? person)
    {
        var slots = _chosen.Somebody.ToList();
        slots[slot] = slots[slot] with { PersonId = person };
        _chosen = _chosen with { Somebody = slots };
        Changed();
    }

    private void Flip(int slot, MeetingPersonRole named)
    {
        var slots = _chosen.Somebody.ToList();
        slots[slot] = slots[slot].Flipped(named);
        _chosen = _chosen with { Somebody = slots };
        _status.Nothing();
        ShowTheStatus();
    }

    private void ShowTheStatus()
    {
        StatusText.Text = _status.In(_language);
        StatusText.Visibility = _status.IsSaying ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task AskWhoTheyAre(MeetingAsClassified read, int slot, Person? correcting)
    {
        var organizations = read.Tree
            .Where(node => node.ParentId is null && node.Kind is NodeKind.Organization)
            .ToArray();

        var notOffered = read.Everybody
            .Select(found => found.Person.Id)
            .Where(id => id == read.Me?.Id || StandsInAnotherPlace(id, slot))
            .ToHashSet();

        var openedOver = new OpenedOver(
            read.Meeting.Id,
            [.. _chosen.Somebody.Where(place => place.PersonId is not null).Select(place => place.PersonId!.Value)],
            [.. _chosen.Links.Select(link => link.Node)],
            notOffered);

        var made = await AskingWhoTheyAre.AskAsync(
            Corpus(), openedOver, _language, Root.XamlRoot, organizations, correcting);

        if (made is { } id)
        {
            Draw(theDraftToo: false);
            PutSomebodyIn(slot, id);
            return;
        }

        Render();
    }

    private void OnLeaveItUnclassified(object sender, RoutedEventArgs e)
    {
        _chosen = MeetingFiling.Nothing;
        Unlit();
        _deeper.Clear();
        _naming = null;
        Changed();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_meeting is not { } meeting || Corpus().Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.Open(folder);
            new MeetingClassifying(context, TimeProvider.System).Save(meeting, _chosen);
        }
        catch (MeetingStageException gone)
        {
            _status.Says(UiTexts.ThatIsNoLongerHowItWas, gone.Message);
            Render();
            return;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            _status.Says(UiTexts.ThatDidNotGoThrough, refused.Message);
            Render();
            return;
        }

        Close();
        Filed?.Invoke(this, meeting);
    }

    public void GoBack()
    {
        Close();
        Left?.Invoke(this, EventArgs.Empty);
    }

    private sealed record AFieldOnAPill
    {
        private AFieldOnAPill(MeetingNodeRole role, int row, int level, NodeKind? placed, Guid? correcting)
        {
            Role = role;
            Row = row;
            Level = level;
            Placed = placed;
            Correcting = correcting;
        }

        public MeetingNodeRole Role { get; }

        public int Row { get; }

        public int Level { get; }

        public NodeKind? Placed { get; }

        public Guid? Correcting { get; }

        public string? Typed { get; set; }

        public bool Opened { get; set; }

        public static AFieldOnAPill ANewOne(MeetingNodeRole role, int row, int level, NodeKind? placed) =>
            new(role, row, level, placed, null);

        public static AFieldOnAPill ACorrection(MeetingNodeRole role, int row, int level, Guid node) =>
            new(role, row, level, null, node);

        public bool StandsIn(MeetingNodeRole role, int row, int level) =>
            Role == role && Row == row && Level == level;
    }
}
