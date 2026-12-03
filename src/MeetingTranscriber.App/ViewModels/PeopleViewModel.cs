using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed record LabelBranch(string Name, int Depth);

// A person in Settings › People: one line, which opens on the tree of their labels.
public sealed partial class PersonRow(
    Guid id,
    string name,
    bool isMe,
    string meetings,
    int labelCount,
    IReadOnlyList<LabelBranch> labels,
    IAsyncRelayCommand editLabels,
    IAsyncRelayCommand rename,
    IAsyncRelayCommand delete) : ObservableObject
{
    public string Name { get; } = name;

    public bool IsMe { get; } = isMe;

    public string Meetings { get; } = meetings;

    public string LabelCount { get; } = labelCount switch
    {
        0 => "People_NoLabels".GetLocalized(),
        1 => "People_OneLabel".GetLocalized(),
        _ => "People_LabelsCounted".GetLocalized(labelCount),
    };

    public IReadOnlyList<LabelBranch> Labels { get; } = labels;

    public bool HasLabels => Labels.Count > 0;

    public IAsyncRelayCommand EditLabels { get; } = editLabels;

    public IAsyncRelayCommand Rename { get; } = rename;

    public IAsyncRelayCommand Delete { get; } = delete;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Chevron), nameof(Says))]
    public partial bool IsExpanded { get; set; }

    public string Chevron => IsExpanded ? "\uE70E" : "\uE70D";

    public string Says => (IsExpanded ? "People_LabelsShown" : "People_LabelsHidden").GetLocalized(Name);

    public string Actions => "People_WhatToDoWith".GetLocalized(Name);

    public string ActionsId => $"person-{id}-actions";

    public string LabelsId => $"person-{id}-labels";

    public string RowId => $"person-{id}";

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;
}

public sealed partial class PeopleViewModel(
    AppSession session,
    IPersonDirectory people,
    Func<LabelPickerViewModel> picker,
    IDialogService dialogs,
    INotificationService notifications,
    CommandGuard guard)
    : ObservableObject
{
    private static readonly PersonLookupContext Nowhere = new(Guid.Empty, []);

    public ObservableCollection<PersonRow> People { get; } = [];

    [ObservableProperty]
    public partial string Unreadable { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public void Refresh()
    {
        People.Clear();
        Unreadable = string.Empty;

        if (session.Corpus?.Folder is not { } folder)
        {
            Unreadable = "Common_TheCorpusCouldNotBeOpened".GetLocalized(session.Corpus?.Path);
            return;
        }

        try
        {
            foreach (var listed in people.All(folder))
            {
                var deepest = Deepest([.. listed.Manual, .. Learned(listed)]).ToArray();

                People.Add(new PersonRow(
                    listed.Person.Id,
                    listed.Person.DisplayName,
                    listed.Person.IsMe,
                    Meetings(listed.Meetings),
                    deepest.Length,
                    Tree(deepest),
                    new AsyncRelayCommand(() => guard.RunAsync(() => EditLabelsAsync(listed))),
                    new AsyncRelayCommand(() => guard.RunAsync(() => RenameAsync(listed.Person))),
                    // The microphone's voice is named after me, so me is renamed but never deleted.
                    new AsyncRelayCommand(() => guard.RunAsync(() => DeleteAsync(folder, listed)), () => !listed.Person.IsMe)));
            }
        }
        catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
        {
            Unreadable = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
        }

        IsEmpty = People.Count == 0;
    }

    // Only the labels set by hand are edited; the learned ones show ticked and follow the meetings.
    private Task EditLabelsAsync(ListedPerson listed)
    {
        var labels = picker();
        labels.For(new Labelled(listed.Person.Id, IsAPerson: true), listed.Manual, [], Learned(listed), Refresh);
        return labels.AddCommand.ExecuteAsync(null);
    }

    // I speak in every meeting, so what I learned from them says nothing about me.
    private static IReadOnlyList<LabelPath> Learned(ListedPerson listed) => listed.Person.IsMe ? [] : listed.Learned;

    // A label inside another one shown says that one too: TechSed › Corresur stands for TechSed.
    private static IEnumerable<LabelPath> Deepest(IReadOnlyList<LabelPath> paths) =>
        paths.Where(path => !paths.Any(other => other.Steps.Count > path.Steps.Count && other.Holds(path.Deepest.Id)));

    // Every label on the way down to those, once, each right after the one it is inside.
    private static LabelBranch[] Tree(IEnumerable<LabelPath> deepest) =>
        [.. deepest
            .SelectMany(path => path.Steps.Select((_, at) => path.Names.Take(at + 1).ToArray()))
            .DistinctBy(names => string.Join('\0', names))
            .OrderBy(names => string.Join('\0', names), StringComparer.CurrentCultureIgnoreCase)
            .Select(names => new LabelBranch(names[^1], names.Length - 1))];

    private async Task RenameAsync(Person person)
    {
        await dialogs.AskWhoAsync(Nowhere, person);
        Refresh();
    }

    private async Task DeleteAsync(DirectoryInfo folder, ListedPerson listed)
    {
        var name = listed.Person.DisplayName;

        if (!await dialogs.ConfirmAsync(
            "People_DeleteThisPerson".GetLocalized(name),
            "People_DeletingRewrites".GetLocalized(Meetings(listed.Meetings)),
            "Meeting_Delete".GetLocalized(),
            "Common_Cancel".GetLocalized()))
        {
            return;
        }

        try
        {
            if (!await Task.Run(() => people.Delete(folder, listed.Person)))
            {
                notifications.Info("Common_ThatIsNoLongerHowItWas".GetLocalized());
            }
        }
        catch (RenderException unrendered)
        {
            notifications.Warning("People_DeletedButStillNamedIn".GetLocalized(name, Meetings(unrendered.Meetings.Count)));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        Refresh();
    }

    private static string Meetings(int count) =>
        count == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(count);
}
