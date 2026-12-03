using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class LabelNode(Guid id, string name, int depth, Action<LabelNode> toggle) : ObservableObject
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;

    public int Depth { get; } = depth;

    [ObservableProperty]
    public partial string? Meetings { get; set; }

    public string ChooseId => $"label-{Id}";

    // Null when it is not chosen itself but a label inside it is: its path is implied.
    [ObservableProperty]
    public partial bool? IsChosen { get; set; }

    // A person's label that follows from the meetings they spoke in: ticked, and only those take it off.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree))]
    public partial bool IsLearned { get; set; }

    public bool IsFree => !IsLearned;

    [RelayCommand]
    private void Toggle() => toggle(this);
}

public sealed partial class TypeNode(Guid id, string name, Action<TypeNode> toggle) : ObservableObject
{
    public Guid Id { get; } = id;

    public string Name { get; } = DisplayFormatter.Tagged(name);

    [ObservableProperty]
    public partial string? Meetings { get; set; }

    public string ChooseId => $"type-{Id}";

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    [RelayCommand]
    private void Toggle() => toggle(this);
}

public sealed record LabelOption(string Id, string Says, string? Uses, IRelayCommand Choose);

// The chip after the labels that opens the picker.
public sealed record AddChip(string Id, IRelayCommand Add);

// What a meeting or a person is labelled with, as chips, and the picker behind the chip that adds one:
// the project tree with each project one tick away, for a meeting the types beside it, and one box that
// finds a project by any part of its path or a type by its name, or makes either. Each choice is written
// as it is made; whoever shows the chips hears once the picker closes. People carry projects only.
public sealed partial class LabelPickerViewModel(
    AppSession session,
    ILabelService labels,
    INavigationService navigation,
    IDialogService dialogs) : ObservableObject
{
    private const int MostOffered = 8;

    private static readonly char[] PathSeparators = ['/', '›', '>'];

    private readonly Dictionary<Guid, LabelNode> _nodes = [];
    private Labelled _holder;
    private Action _changed = () => { };
    private IReadOnlyList<LabelPath> _learned = [];
    private IReadOnlyList<LabelUse> _all = [];
    private IReadOnlyList<Guid> _chosen = [];
    private IReadOnlyList<TypeUse> _types = [];
    private IReadOnlyList<Guid> _typed = [];
    private bool _wrote;

    // The projects, then the types, then the chip that adds either.
    public ObservableCollection<object> Chips { get; } = [];

    public ObservableCollection<TypeNode> Types { get; } = [];

    public ObservableCollection<LabelOption> TypeOptions { get; } = [];

    // The tree as rows, each label right after the one it is inside.
    public ObservableCollection<LabelNode> Rows { get; } = [];

    public ObservableCollection<LabelOption> Options { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearching), nameof(IsBrowsing), nameof(IsBrowsingTypes), nameof(HasNoTree), nameof(HasNoTypes))]
    public partial string Typed { get; set; } = string.Empty;

    public bool IsSearching => Typed.Trim().Length > 0;

    public bool IsBrowsing => !IsSearching && Rows.Count > 0;

    public bool IsBrowsingTypes => !IsSearching && Types.Count > 0;

    public bool IsForAMeeting => !_holder.IsAPerson;

    // Said only while browsing: searching offers to make the first one instead.
    public bool HasNoTree => !IsSearching && Rows.Count == 0;

    public bool HasNoTypes => !IsSearching && Types.Count == 0;

    [ObservableProperty]
    public partial bool HasProjectOptions { get; private set; }

    [ObservableProperty]
    public partial bool HasTypeOptions { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    public void For(
        Labelled holder, IReadOnlyList<LabelPath> chosen, IReadOnlyList<MeetingType> types, IReadOnlyList<LabelPath> learned, Action changed)
    {
        _holder = holder;
        _changed = changed;
        _learned = learned;
        _chosen = [.. chosen.Select(path => path.Deepest.Id)];
        _typed = [.. types.Select(type => type.Id)];
        OnPropertyChanged(nameof(IsForAMeeting));
        ShowChips(chosen, [.. types.Select(type => (type.Id, type.Name))]);
    }

    [RelayCommand]
    private async Task Add()
    {
        Typed = string.Empty;
        Status = string.Empty;
        Read();
        await dialogs.ChooseLabelsAsync(this);
        Close();
    }

    private void Close()
    {
        if (_wrote)
        {
            _wrote = false;
            _changed();
        }
    }

    // Enter takes the first thing offered.
    public void ChooseFirst() => Options.Concat(TypeOptions).FirstOrDefault()?.Choose.Execute(null);

    partial void OnTypedChanged(string value) => Offer();

    private void Read()
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            _all = labels.All(folder);
            _chosen = labels.Of(folder, _holder);
            _types = IsForAMeeting ? labels.Types(folder) : [];
            _typed = IsForAMeeting ? labels.TypesOf(folder, _holder.Id) : [];
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
        }

        // The rows stay as they are while the tree does, so ticking one does not rebuild the list under it.
        if (!_all.Select(use => use.Path.Deepest.Id).SequenceEqual(Rows.Select(node => node.Id)))
        {
            Rows.Clear();
            _nodes.Clear();

            foreach (var use in _all)
            {
                var label = use.Path.Deepest.Id;
                Rows.Add(_nodes[label] = new LabelNode(label, use.Path.Deepest.Name, use.Path.Steps.Count - 1, Toggle));
            }
        }

        foreach (var use in _all)
        {
            _nodes[use.Path.Deepest.Id].Meetings = use.Meetings == 0 ? null : Meetings(use.Meetings);
        }

        if (!_types.Select(use => use.Id).SequenceEqual(Types.Select(node => node.Id)))
        {
            Types.Clear();
            foreach (var use in _types)
            {
                Types.Add(new TypeNode(use.Id, use.Name, ToggleType));
            }
        }

        foreach (var (node, use) in Types.Zip(_types))
        {
            node.IsChosen = _typed.Contains(node.Id);
            node.Meetings = use.Meetings == 0 ? null : Meetings(use.Meetings);
        }

        OnPropertyChanged(nameof(IsBrowsing));
        OnPropertyChanged(nameof(IsBrowsingTypes));
        OnPropertyChanged(nameof(HasNoTree));
        OnPropertyChanged(nameof(HasNoTypes));
        Tick();
        ShowChips(
            [.. _all.Select(use => use.Path).Where(path => _chosen.Contains(path.Deepest.Id))],
            [.. _types.Where(use => _typed.Contains(use.Id)).Select(use => (use.Id, use.Name))]);
        Offer();
    }

    private void Tick()
    {
        var learned = _learned.Select(path => path.Deepest.Id).Except(_chosen).ToHashSet();
        var implied = _chosen.Concat(learned).SelectMany(label => PathOf(label).Steps).Select(step => step.Id).ToHashSet();

        foreach (var node in _nodes.Values)
        {
            node.IsLearned = learned.Contains(node.Id);
            node.IsChosen = _chosen.Contains(node.Id) || node.IsLearned ? true : implied.Contains(node.Id) ? null : false;
        }
    }

    private void ShowChips(IReadOnlyList<LabelPath> chosen, IReadOnlyList<(Guid Id, string Name)> types)
    {
        Chips.Clear();

        foreach (var path in chosen)
        {
            var label = path.Deepest.Id;
            Chips.Add(new LabelChip(label, DisplayFormatter.Inside([.. path.Names]), Opening(label), new RelayCommand(() =>
            {
                Write([.. _chosen.Where(other => other != label)]);
                Close();
            })));
        }

        foreach (var (type, name) in types)
        {
            Chips.Add(new LabelChip(type, DisplayFormatter.Tagged(name), Opening(type), new RelayCommand(() =>
            {
                WriteTypes([.. _typed.Where(other => other != type)]);
                Close();
            })));
        }

        Chips.Add(new AddChip($"label-add-{_holder.Id}", AddCommand));
    }

    private RelayCommand Opening(Guid label) => new(() => navigation.NavigateTo<LabelViewModel>(label));

    // A label goes on with its whole path, taking the place of any chosen label above it. A label only
    // implied by one chosen inside it comes off with everything inside it, as a half-ticked box does.
    private void Toggle(LabelNode node)
    {
        if (_chosen.Contains(node.Id))
        {
            Write([.. _chosen.Where(label => label != node.Id)]);
        }
        else if (node.IsChosen is null)
        {
            Write([.. _chosen.Where(label => !PathOf(label).Holds(node.Id))]);
        }
        else
        {
            Choose(node.Id);
        }
    }

    private void ToggleType(TypeNode node) =>
        WriteTypes(_typed.Contains(node.Id) ? [.. _typed.Where(type => type != node.Id)] : [.. _typed, node.Id]);

    private void ChooseType(Guid type)
    {
        if (!_typed.Contains(type))
        {
            WriteTypes([.. _typed, type]);
        }
        else
        {
            Typed = string.Empty;
        }
    }

    private void Choose(Guid label)
    {
        var path = PathOf(label);
        Write([.. _chosen.Where(other => !path.Holds(other)), label]);
    }

    private void Write(IReadOnlyCollection<Guid> labelled)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            labels.Label(folder, _holder, labelled);
            _wrote = true;
            Status = string.Empty;
            Typed = string.Empty;
            Read();
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
        }
    }

    private void WriteTypes(IReadOnlyCollection<Guid> types)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            labels.SetTypes(folder, _holder.Id, types);
            _wrote = true;
            Status = string.Empty;
            Typed = string.Empty;
            Read();
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
        }
    }

    private void CreateType(string name)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        Guid made;
        try
        {
            made = labels.CreateType(folder, name);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return;
        }

        Read();
        ChooseType(made);
    }

    private void Create(Guid? parent, string name)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        Guid made;
        try
        {
            made = labels.Create(folder, parent, name);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return;
        }

        Read();
        Choose(made);
    }

    // What is typed finds projects by any part of their path and types by their name, the most used
    // first. When nothing does, it is offered as a new type, and as a new project: at the top, inside each
    // project on this one's paths, or, typed as a path ("TechSed / Isolario"), inside the one it names.
    private void Offer()
    {
        Options.Clear();
        TypeOptions.Clear();
        OfferTypes();
        OfferProjects();
        HasProjectOptions = Options.Count > 0;
        HasTypeOptions = TypeOptions.Count > 0;
    }

    private void OfferTypes()
    {
        if (!IsSearching)
        {
            return;
        }

        foreach (var use in _types
            .Where(use => use.Matches(Typed))
            .OrderByDescending(use => use.Meetings)
            .Take(MostOffered))
        {
            TypeOptions.Add(new LabelOption(
                $"type-pick-{use.Id}",
                DisplayFormatter.Tagged(use.Name),
                use.Meetings == 0 ? null : Meetings(use.Meetings),
                new RelayCommand(() => ChooseType(use.Id))));
        }
    }

    private void OfferProjects()
    {
        if (!IsSearching)
        {
            return;
        }

        foreach (var use in _all
            .Where(use => use.Path.Matches(Typed))
            .OrderByDescending(use => use.Meetings)
            .ThenBy(use => string.Join('\0', use.Path.Names), StringComparer.CurrentCulture)
            .Take(MostOffered))
        {
            var label = use.Path.Deepest.Id;
            Options.Add(new LabelOption(
                $"label-pick-{label}",
                DisplayFormatter.Inside([.. use.Path.Names]),
                use.Meetings == 0 ? null : Meetings(use.Meetings),
                new RelayCommand(() => Choose(label))));
        }

        if (Options.Count > 0 || TypeOptions.Count > 0)
        {
            return;
        }

        var parts = Typed.Split(PathSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return;
        }

        var name = parts[^1];
        if (IsForAMeeting && parts.Length == 1)
        {
            TypeOptions.Add(new LabelOption("type-create", "Labels_CreateAsAType".GetLocalized(name), null, new RelayCommand(() => CreateType(name))));
        }

        IEnumerable<LabelPath> inside;

        if (parts.Length > 1)
        {
            var above = parts[..^1];
            inside = _all.Select(use => use.Path).Where(path => path.Names.SequenceEqual(above, StringComparer.CurrentCultureIgnoreCase));
        }
        else
        {
            Options.Add(new LabelOption("label-create-top", "Labels_CreateAtTheTop".GetLocalized(name), null, new RelayCommand(() => Create(null, name))));
            inside = _chosen.SelectMany(label => PathOf(label).Steps).Distinct().Select(step => PathOf(step.Id));
        }

        foreach (var path in inside.Where(path => path.Steps.Count <= Label.MaxDepth))
        {
            var parent = path.Deepest.Id;
            Options.Add(new LabelOption(
                $"label-create-in-{parent}",
                "Labels_CreateInside".GetLocalized(name, DisplayFormatter.Inside([.. path.Names])),
                null,
                new RelayCommand(() => Create(parent, name))));
        }
    }

    private LabelPath PathOf(Guid label) => _all.First(use => use.Path.Deepest.Id == label).Path;

    private static string Meetings(int count) =>
        count == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(count);
}
