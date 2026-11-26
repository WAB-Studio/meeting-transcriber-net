using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed record ShapeChip(string Name, string? Description, bool IsChosen, bool IsByHand, IRelayCommand Choose);

public sealed record ClassificationColumn(bool IsClosed, string Text, string OpenId, IReadOnlyList<ClassificationPath> Paths, IRelayCommand Add)
{
    public bool IsOpened => !IsClosed;

    public bool IsEmpty => !IsClosed && Paths.Count == 0;
}

public sealed record ClassificationPath(IReadOnlyList<PathLevel> Levels, string? Deeper, string DeeperId, IRelayCommand OpenDeeper)
{
    public bool HasDeeper => Deeper is not null;
}

public sealed record PathLevel(bool HasChevron, Picker? Picker, NameField? Field)
{
    public bool IsPicking => Picker is not null;

    public bool IsNaming => Field is not null;
}

public sealed record PersonPlace(string Label, Picker Picker, IReadOnlyList<PersonBadge> Badges, string Belonged);

public sealed record PersonBadge(string Text, bool IsOn, IRelayCommand Flip);

public sealed partial class Picker : ObservableObject
{
    private readonly int _initial;
    private readonly Action<int> _picked;

    public Picker(IReadOnlyList<string> options, int selected, string placeholder, string name, string id, IRelayCommand? correct, Action<int> picked)
    {
        Options = options;
        Placeholder = placeholder;
        Name = name;
        Id = id;
        Correct = correct;
        _initial = selected;
        _picked = picked;
        SelectedIndex = selected;
    }

    public IReadOnlyList<string> Options { get; }

    public string Placeholder { get; }

    public string Name { get; }

    public string Id { get; }

    public string CorrectId => $"{Id}-correct";

    public IRelayCommand? Correct { get; }

    public bool CanCorrect => Correct is not null;

    [ObservableProperty]
    public partial int SelectedIndex { get; set; }

    partial void OnSelectedIndexChanged(int value)
    {
        if (value >= 0 && value != _initial)
        {
            _picked(value);
        }
    }
}

public sealed partial class NameField(
    MeetingNodeRole role, int row, int level, NodeKind? placed, Node? correcting, string label, Action<NameField> save, Action<NameField> cancel)
    : ObservableObject
{
    public MeetingNodeRole Role { get; } = role;

    public int Row { get; } = row;

    public int Level { get; } = level;

    public NodeKind? Placed { get; } = placed;

    public Node? Correcting { get; } = correcting;

    public string Label { get; } = label;

    public string Id => $"{Role}-{Row}-{Level}";

    public string SaveId => $"{Id}-save";

    public string CancelId => $"{Id}-cancel";

    public bool Opened { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = correcting?.Name ?? string.Empty;

    public bool StandsIn(MeetingNodeRole role, int row, int level) => Role == role && Row == row && Level == level;

    [RelayCommand]
    private void Save() => save(this);

    [RelayCommand]
    private void Cancel() => cancel(this);
}

public sealed partial class MeetingClassificationViewModel(
    AppSession session, MeetingClassificationService classification, INavigationService navigation, IDialogService dialogs) : ObservableObject, INavigationAware
{
    private readonly HashSet<(MeetingNodeRole Role, int Row)> _deeper = [];
    private Guid? _meeting;
    private MeetingAsClassified? _read;
    private MeetingFiling _chosen = MeetingFiling.Nothing;
    private NameField? _naming;
    private Guid? _keptChosen;
    private bool _correctingKept;

    [ObservableProperty]
    public partial string? WhichMeeting { get; private set; }

    [ObservableProperty]
    public partial string? ShapeDescription { get; private set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    [ObservableProperty]
    public partial bool IsLoaded { get; private set; }

    [ObservableProperty]
    public partial bool ShowsKeepingIt { get; private set; }

    [ObservableProperty]
    public partial bool IsKeptLit { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RememberCommand))]
    public partial string KeptName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ShapeChip> Chips { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ClassificationColumn> Columns { get; private set; } = [];

    [ObservableProperty]
    public partial string? MeName { get; private set; }

    [ObservableProperty]
    public partial string? MeBelonged { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PersonPlace> People { get; private set; } = [];

    public void OnNavigatedTo(object? parameter)
    {
        var meeting = (Guid)parameter!;
        _meeting = meeting;
        ResetTheDraft();
        Load();

        if (_read is { } read)
        {
            _chosen = read.Chosen;
        }

        Refresh();
    }

    public void OnNavigatedFrom(bool goingBack)
    {
        _meeting = null;
        _read = null;
        Status = null;
        ResetTheDraft();
        Refresh();
    }

    public void Refresh()
    {
        if (_read is not { } read)
        {
            WhichMeeting = null;
            ShapeDescription = null;
            IsLoaded = false;
            ShowsKeepingIt = false;
            IsKeptLit = false;
            _correctingKept = false;
            Chips = [];
            Columns = [];
            MeName = null;
            MeBelonged = null;
            People = [];
            RememberCommand.NotifyCanExecuteChanged();
            return;
        }

        IsLoaded = true;
        WhichMeeting = DisplayFormatter.Which(read.Meeting);
        ShapeDescription = _chosen.Shape is { } lit ? WhatTheShapeOpens(lit) : null;

        Chips =
        [
            .. Enum.GetValues<MeetingShape>().Select(shape => new ShapeChip(
                Say(Named(shape)), Say(Described(shape)), _chosen.Shape == shape, shape is MeetingShape.FilledByHand, new RelayCommand(() => ChooseTheShape(shape)))),
            .. read.Kept.Select(kept => new ShapeChip(
                kept.Template.Name, null, _keptChosen == kept.Template.Id, false, new RelayCommand(() => ChooseTheKept(kept)))),
        ];

        var litKept = LitKept();
        if (litKept is null)
        {
            _keptChosen = null;
        }

        ShowsKeepingIt = litKept is not null || _chosen.Shape is MeetingShape.FilledByHand;
        IsKeptLit = litKept is not null;
        RememberCommand.NotifyCanExecuteChanged();

        Columns = TheColumns(read);
        MeName = read.Me?.DisplayName;
        MeBelonged = read.Me is { } me ? WhereTheyBelonged(read, me.Id) : null;
        People = [.. _chosen.Somebody.Select((person, slot) => APlaceForSomebody(read, slot, person))];
    }

    private bool CanRemember() =>
        !_correctingKept && !string.IsNullOrWhiteSpace(KeptName) && (_chosen.Links.Count > 0 || _chosen.Named.Count > 0);

    [RelayCommand(CanExecute = nameof(CanRemember))]
    private void Remember()
    {
        var name = KeptName.Trim();
        var made = Guid.Empty;

        if (Try(root =>
        {
            made = classification.Keep(root, name, _chosen);
            return true;
        }))
        {
            _keptChosen = made;
            KeptWasWritten();
        }
        else
        {
            Refresh();
        }
    }

    public void CorrectKeptName()
    {
        if (LitKept() is not { } lit)
        {
            return;
        }

        _correctingKept = true;
        KeptName = lit.Template.Name;
        Refresh();
    }

    public void KeptNameEntered()
    {
        if (_correctingKept)
        {
            RenameKept();
        }
        else if (CanRemember())
        {
            Remember();
        }
    }

    public void KeptNameLeft()
    {
        if (_correctingKept)
        {
            PutTheLineBack();
        }
    }

    [RelayCommand]
    private void DiscardKept()
    {
        if (LitKept() is not { } lit)
        {
            return;
        }

        if (Try(root =>
        {
            classification.Discard(root, lit.Template);
            return true;
        }))
        {
            _keptChosen = null;
            KeptWasWritten();
        }
        else
        {
            Refresh();
        }
    }

    [RelayCommand]
    private void LeaveItUnclassified()
    {
        _chosen = MeetingFiling.Nothing;
        Unlit();
        _deeper.Clear();
        _naming = null;
        Changed();
    }

    [RelayCommand]
    private void Save()
    {
        if (_meeting is not { } meeting)
        {
            return;
        }

        var unnamed = false;

        if (!Try(root =>
        {
            classification.Save(root, meeting, _chosen);
            unnamed = classification.HasUnnamedVoices(root, meeting);
            return true;
        }))
        {
            Refresh();
            return;
        }

        navigation.GoBack();

        if (unnamed)
        {
            navigation.NavigateTo<SpeakerNamesViewModel>(meeting);
        }
    }

    [RelayCommand]
    private void AddSomebody()
    {
        _chosen = _chosen with { Somebody = [.. _chosen.Somebody, ChosenPerson.NobodyYet] };
        Changed();
    }

    private void RenameKept()
    {
        var lit = LitKept();
        var name = KeptName.Trim();

        if (lit is null || name.Length == 0)
        {
            PutTheLineBack();
            return;
        }

        if (Try(root => classification.RenameKept(root, lit.Template, name), lit.Template.Name))
        {
            KeptWasWritten();
        }
        else
        {
            Refresh();
        }
    }

    private void PutTheLineBack()
    {
        _correctingKept = false;
        KeptName = LitKept()?.Template.Name ?? string.Empty;
        Refresh();
    }

    private void KeptWasWritten()
    {
        _correctingKept = false;
        KeptName = string.Empty;
        Load();
        Refresh();
    }

    private KeptClassification? LitKept() => _read?.Kept.FirstOrDefault(kept => kept.Template.Id == _keptChosen);

    private void ChooseTheKept(KeptClassification kept)
    {
        _chosen = _chosen.FilledFrom(kept.Fills);
        _keptChosen = kept.Template.Id;
        _correctingKept = false;
        KeptName = kept.Template.Name;
        _deeper.Clear();
        _naming = null;
        Changed();
    }

    private void ChooseTheShape(MeetingShape shape)
    {
        _chosen = _chosen.ShapedBy(shape);
        Unlit();
        _deeper.Clear();
        _naming = null;
        Changed();
    }

    private void Unlit()
    {
        _keptChosen = null;
        _correctingKept = false;
        KeptName = string.Empty;
    }

    private void ResetTheDraft()
    {
        _chosen = MeetingFiling.Nothing;
        _deeper.Clear();
        _naming = null;
        _keptChosen = null;
        _correctingKept = false;
        KeptName = string.Empty;
    }

    private void Load()
    {
        _read = null;
        Status = null;

        if (_meeting is { } meeting)
        {
            Try(root =>
            {
                _read = classification.Read(root, meeting);
                return true;
            });
        }
    }

    private void Changed()
    {
        Status = null;
        Refresh();
    }

    private bool Try(Func<DirectoryInfo, bool> write, object? gone = null)
    {
        if (session.Corpus?.Folder is not { } root)
        {
            Status = Say(UiTexts.TheCorpusCouldNotBeOpened, session.Corpus?.Path);
            return false;
        }

        try
        {
            if (write(root))
            {
                return true;
            }

            Status = Say(UiTexts.ThatIsNoLongerHowItWas, gone);
        }
        catch (MeetingStageException stale)
        {
            Status = Say(UiTexts.ThatIsNoLongerHowItWas, stale.Message);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = Say(UiTexts.ThatDidNotGoThrough, refused.Message);
        }

        return false;
    }

    private string Say(UiText text, params object?[] values) => session.Text(text, values);

    private IReadOnlyList<ClassificationColumn> TheColumns(MeetingAsClassified read)
    {
        var byHand = _chosen.Shape is null or MeetingShape.FilledByHand;
        var columns = new List<ClassificationColumn>();

        foreach (var role in Enum.GetValues<MeetingNodeRole>())
        {
            var paths = _chosen.Column(role);
            var opened = role is MeetingNodeRole.WorkOf
                || (_chosen.Shape is { } lit && MeetingShapes.Opens(lit).Paths(role) > 0)
                || paths.Count > 0;

            if (!opened && !byHand)
            {
                continue;
            }

            columns.Add(new ClassificationColumn(
                !opened,
                Say(opened ? Heading(role) : OpenColumn(role)),
                $"{role}-open",
                opened ? [.. paths.Select((path, row) => APath(read, role, row, path))] : [],
                new RelayCommand(() => AddAPath(role))));
        }

        return columns;
    }

    private ClassificationPath APath(MeetingAsClassified read, MeetingNodeRole role, int row, ChosenPath path)
    {
        var count = Math.Max(1, path.Nodes.Count + (_deeper.Contains((role, row)) ? 1 : 0));
        var deepest = path.Deepest is { } node ? read.Tree.FirstOrDefault(found => found.Id == node) : null;
        var deeper = count == path.Nodes.Count && deepest is not null && Node.Holds(deepest.Kind) is not null
            ? Say(Named(NameAt(role, count)))
            : null;

        return new ClassificationPath(
            [.. Enumerable.Range(0, count).Select(level => ALevel(read, role, row, path, level))],
            deeper,
            $"{role}-{row}-deeper",
            new RelayCommand(() =>
            {
                _deeper.Add((role, row));
                Changed();
            }));
    }

    private PathLevel ALevel(MeetingAsClassified read, MeetingNodeRole role, int row, ChosenPath path, int level)
    {
        if (_naming is { } field && field.StandsIn(role, row, level))
        {
            return new PathLevel(level > 0, null, field);
        }

        Guid? standing = level < path.Nodes.Count ? path.Nodes[level] : null;
        var parent = level > 0 && level <= path.Nodes.Count
            ? read.Tree.FirstOrDefault(node => node.Id == path.Nodes[level - 1])
            : null;
        var name = NameAt(role, level);
        var extras = new List<(UiText Words, Action Chose)>();

        if (level == 0)
        {
            extras.Add((UiTexts.ANewOrganization, () => StartNaming(role, row, level, NodeKind.Organization, null)));

            if (BelongsToNobody(name))
            {
                extras.Add((UiTexts.WorkThatIsNobodysInParticular, () => StartNaming(role, row, level, NodeKind.Initiative, null)));
            }
        }
        else
        {
            extras.Add((UiTexts.NameANewOne, () => StartNaming(role, row, level, parent is { } above ? Node.Holds(above.Kind) : null, null)));
        }

        var here = standing is { } id ? read.Tree.FirstOrDefault(node => node.Id == id) : null;

        return new PathLevel(
            level > 0,
            APicker(
                [.. WhatMayStandAt(read, role, path, level, name, standing).Select(node => (node.Id, node.Name))],
                standing,
                extras,
                Named(name),
                Say(Named(name)),
                $"{role}-{row}-{level}",
                chosen => PutAt(role, row, level, chosen),
                here is null ? null : () => StartNaming(role, row, level, null, here)),
            null);
    }

    private Picker APicker(
        IReadOnlyList<(Guid Id, string Name)> offered,
        Guid? standing,
        IReadOnlyList<(UiText Words, Action Chose)> extras,
        UiText placeholder,
        string nameWhenEmpty,
        string id,
        Action<Guid?> chose,
        Action? correct)
    {
        var at = offered.ToList().FindIndex(one => one.Id == standing);

        return new Picker(
            [Say(UiTexts.NoneOfThese), .. offered.Select(one => one.Name), .. extras.Select(one => Say(one.Words))],
            at < 0 ? -1 : at + 1,
            Say(placeholder),
            at < 0 ? nameWhenEmpty : offered[at].Name,
            id,
            correct is null ? null : new RelayCommand(correct),
            index =>
            {
                if (index > offered.Count)
                {
                    extras[index - offered.Count - 1].Chose();
                }
                else
                {
                    chose(index == 0 ? null : offered[index - 1].Id);
                }
            });
    }

    private static IEnumerable<Node> WhatMayStandAt(
        MeetingAsClassified read, MeetingNodeRole role, ChosenPath path, int level, PlaceName name, Guid? standing)
    {
        var holds = MeetingShapes.Holds(name);

        var under = level == 0
            ? read.Tree.Where(node => node.ParentId is null
                && (node.Kind == holds || node.Id == standing || (BelongsToNobody(name) && node.Kind is NodeKind.Initiative)))
            : level <= path.Nodes.Count
                ? read.Tree.Where(node => node.ParentId == path.Nodes[level - 1])
                : [];

        return under
            .OrderByDescending(node => read.NodesUsed.GetValueOrDefault((node.Id, role)))
            .ThenBy(node => node.Name, StringComparer.Ordinal);
    }

    private static bool BelongsToNobody(PlaceName name) => name is PlaceName.Organization or PlaceName.OtherOrganization;

    private void StartNaming(MeetingNodeRole role, int row, int level, NodeKind? placed, Node? correcting)
    {
        _naming = new NameField(
            role, row, level, placed, correcting, Say(correcting is null ? UiTexts.NameANewOne : UiTexts.CorrectThisName), SaveTheName, NeverMind);
        Changed();
    }

    private void NeverMind(NameField field)
    {
        if (_naming == field)
        {
            _naming = null;
            Changed();
        }
    }

    private void SaveTheName(NameField field)
    {
        if (_naming != field || _read is not { } read)
        {
            return;
        }

        var name = field.Text.Trim();
        _naming = null;

        if (name.Length == 0 || (field.Correcting is null && field.Placed is null))
        {
            Changed();
            return;
        }

        if (field.Correcting is { } wrong)
        {
            if (Try(root => classification.RenameNode(root, wrong, name), wrong.Name))
            {
                Load();
            }

            Refresh();
            return;
        }

        var path = _chosen.Column(field.Role)[field.Row];
        var parent = field.Level == 0 ? null : read.Tree.FirstOrDefault(node => node.Id == path.Nodes[field.Level - 1]);
        var made = Guid.Empty;

        if (!Try(root =>
        {
            made = classification.AddNode(root, parent, field.Placed!.Value, name);
            return true;
        }))
        {
            Refresh();
            return;
        }

        Load();
        PutAt(field.Role, field.Row, field.Level, made);
    }

    private void AddAPath(MeetingNodeRole role)
    {
        _chosen = _chosen.With(role, [.. _chosen.Column(role), ChosenPath.Empty]);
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

    private PersonPlace APlaceForSomebody(MeetingAsClassified read, int slot, ChosenPerson person)
    {
        var offered = read.Everybody
            .Select(found => found.Person)
            .Where(found => found.Id != read.Me?.Id)
            .Where(found => found.Id == person.PersonId || !StandsInAnotherPlace(found.Id, slot))
            .OrderByDescending(found => read.PeopleUsed.GetValueOrDefault(found.Id))
            .ThenBy(found => found.DisplayName, StringComparer.Ordinal)
            .ToArray();

        var correctable = offered.FirstOrDefault(found => found.Id == person.PersonId);
        var named = MeetingShapes.Names(_chosen.Shape).Somebody;

        return new PersonPlace(
            Say(Named(slot < named.Count ? named[slot] : PlaceName.Person)),
            APicker(
                [.. offered.Select(found => (found.Id, found.DisplayName))],
                person.PersonId,
                [(UiTexts.NameANewOne, () => _ = AskWhoTheyAre(read, slot, null))],
                UiTexts.ChooseSomebody,
                Say(UiTexts.Who),
                $"who-{slot}",
                chosen => PutSomebodyIn(slot, chosen),
                correctable is null ? null : () => _ = AskWhoTheyAre(read, slot, correctable)),
            [.. Enum.GetValues<MeetingPersonRole>().Select(role => new PersonBadge(
                Say(Badge(role)), person.Carries(role), new RelayCommand(() => Flip(slot, role))))],
            person.PersonId is { } who ? WhereTheyBelonged(read, who) : string.Empty);
    }

    private bool StandsInAnotherPlace(Guid person, int slot) =>
        _chosen.Somebody.Where((_, at) => at != slot).Any(place => place.PersonId == person);

    private string WhereTheyBelonged(MeetingAsClassified read, Guid person) => DisplayFormatter.Beside(
    [
        .. (read.Everybody.FirstOrDefault(found => found.Person.Id == person)?.Belonged ?? []).Select(Spelt),
    ]);

    private string Spelt((Node Organization, UtcTimestamp? Since) spell) => spell.Since is { } since
        ? DisplayFormatter.Beside(spell.Organization.Name, Say(UiTexts.SinceTheYear, DisplayFormatter.Year(since)))
        : spell.Organization.Name;

    private void PutSomebodyIn(int slot, Guid? person)
    {
        var slots = _chosen.Somebody.ToList();
        slots[slot] = slots[slot] with { PersonId = person };
        _chosen = _chosen with { Somebody = slots };
        Changed();
    }

    private void Flip(int slot, MeetingPersonRole role)
    {
        var slots = _chosen.Somebody.ToList();
        slots[slot] = slots[slot].Flipped(role);
        _chosen = _chosen with { Somebody = slots };
        Changed();
    }

    private async Task AskWhoTheyAre(MeetingAsClassified read, int slot, Person? correcting)
    {
        var organizations = read.Tree.Where(node => node.ParentId is null && node.Kind is NodeKind.Organization).ToArray();
        var notOffered = read.Everybody
            .Select(found => found.Person.Id)
            .Where(id => id == read.Me?.Id || StandsInAnotherPlace(id, slot))
            .ToHashSet();

        var openedOver = new OpenedOver(
            read.Meeting.Id,
            [.. _chosen.Somebody.Select(place => place.PersonId).OfType<Guid>()],
            [.. _chosen.Links.Select(link => link.Node)],
            notOffered);

        if (await dialogs.AskWhoAsync(openedOver, organizations, correcting) is { } made)
        {
            Load();
            PutSomebodyIn(slot, made);
            return;
        }

        Refresh();
    }

    private string WhatTheShapeOpens(MeetingShape shape)
    {
        var opens = MeetingShapes.Opens(shape);
        var names = MeetingShapes.Names(shape);
        var generic = MeetingShapes.Names(null).Levels;
        var parts = new List<string> { Say(Described(shape)) };

        foreach (var role in Enum.GetValues<MeetingNodeRole>())
        {
            var levels = names.Levels.TryGetValue(role, out var named) ? named : generic[role];

            for (var path = 0; path < opens.Paths(role); path++)
            {
                parts.Add(string.Join(" › ", levels.Select(level => Say(Named(level)))));
            }
        }

        parts.AddRange(names.Somebody.Select(place => Say(Named(place))));
        return string.Join(" · ", parts);
    }

    private PlaceName NameAt(MeetingNodeRole role, int level)
    {
        if (MeetingShapes.Names(_chosen.Shape).Levels.TryGetValue(role, out var named) && level < named.Count)
        {
            return named[level];
        }

        var generic = MeetingShapes.Names(null).Levels[role];
        return generic[Math.Min(level, generic.Count - 1)];
    }

    private UiText Heading(MeetingNodeRole role) => role is MeetingNodeRole.About ? UiTexts.ItIsAbout : Named(NameAt(role, 0));

    private static UiText OpenColumn(MeetingNodeRole role) =>
        role is MeetingNodeRole.Counterpart ? UiTexts.OpenOtherOrganization : UiTexts.OpenItIsAbout;

    private static UiText Badge(MeetingPersonRole role) =>
        role is MeetingPersonRole.Attended ? UiTexts.TheyWereThere : UiTexts.TheMeetingIsAboutThisPerson;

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
        _ => UiTexts.TheShapeFilledByHand,
    };

    private static UiText Described(MeetingShape shape) => shape switch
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
        _ => UiTexts.DescribesFilledByHand,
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
        _ => UiTexts.PlaceOtherOrganization,
    };
}
