using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

// A label in the tree, or, with no Id, one being added. Its name is edited in place; what is done to it
// is done by the screen it is on.
public sealed partial class LabelRow(LabelsViewModel screen, Guid? id, Guid? parent, string name, int depth, string meetings) : ObservableObject, INamedInPlace
{
    public LabelsViewModel Screen { get; } = screen;

    public Guid? Id { get; } = id;

    public Guid? Parent { get; } = parent;

    public string Name { get; } = name;

    public int Depth { get; } = depth;

    public string Meetings { get; } = meetings;

    public bool IsSaved => Id is not null;

    public bool MayHoldMore => IsSaved && Depth < Label.MaxDepth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    public partial bool IsEditing { get; set; }

    public bool IsShown => !IsEditing;

    [ObservableProperty]
    public partial string Draft { get; set; } = string.Empty;

    public string Actions => "Labels_WhatToDoWith".GetLocalized(Name);

    public bool IsLike(LabelRow other) =>
        IsSaved && !IsEditing && (Id, Parent, Name, Depth, Meetings) == (other.Id, other.Parent, other.Name, other.Depth, other.Meetings);

    // What the list's item says to a screen reader.
    public override string ToString() => Name;

    public string AddInsideName => "Labels_AddInside".GetLocalized(Name);

    public string ActionsId => $"label-{Id}-actions";

    public string AddInsideId => $"label-{Id}-add-inside";

    public string RenameId => $"label-{Id}-rename";

    public string MoveId => $"label-{Id}-move";

    public string DeleteId => $"label-{Id}-delete";

    public void Rename() => Screen.RenameCommand.Execute(this);

    public Task SaveAsync()
    {
        Screen.Save(this);
        return Task.CompletedTask;
    }

    public void Cancel() => Screen.Cancel(this);
}

// Settings › Labels: the tree as rows, each label right after the one it is inside, with the meetings
// under it. Adding and renaming happen in the row; moving is dragging a row onto another, or "Move to…".
public sealed partial class LabelsViewModel(
    AppSession session,
    ILabelService labels,
    IDialogService dialogs,
    INavigationService navigation,
    INotificationService notifications,
    CommandGuard guard) : ObservableObject
{
    private IReadOnlyList<LabelUse> _all = [];

    public ObservableCollection<LabelRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string Unreadable { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public bool HasRows => Rows.Count > 0;

    public void Refresh()
    {
        Unreadable = string.Empty;
        _all = [];

        if (session.Corpus?.Folder is not { } folder)
        {
            Unreadable = "Common_TheCorpusCouldNotBeOpened".GetLocalized(session.Corpus?.Path);
        }
        else
        {
            try
            {
                _all = labels.All(folder);
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                Unreadable = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
            }
        }

        // Rows that did not change stay the same objects, so the list keeps their containers: a menu
        // open on a row, or the focus in it, is not handed to another label when the tree is read again.
        var fresh = _all.Select(use => new LabelRow(
            this, use.Path.Deepest.Id, use.Path.Deepest.ParentId, use.Path.Deepest.Name, use.Path.Steps.Count - 1, Meetings(use.Meetings))).ToArray();

        foreach (var gone in Rows.Where(row => !fresh.Any(row.IsLike)).ToArray())
        {
            Rows.Remove(gone);
        }

        for (var at = 0; at < fresh.Length; at++)
        {
            if (at == Rows.Count || !Rows[at].IsLike(fresh[at]))
            {
                Rows.Insert(at, fresh[at]);
            }
        }

        Counted();
    }

    [RelayCommand]
    private void Add() => Draw(new LabelRow(this, null, null, string.Empty, 0, string.Empty), 0);

    // The new label's row goes last among those inside the label, where it will be once saved.
    [RelayCommand]
    private void AddInside(LabelRow row)
    {
        var after = Rows.IndexOf(row) + 1;
        while (after < Rows.Count && Rows[after].Depth > row.Depth)
        {
            after++;
        }

        Draw(new LabelRow(this, null, row.Id, string.Empty, row.Depth + 1, string.Empty), after);
    }

    [RelayCommand]
    private void Rename(LabelRow row)
    {
        StopEditing();
        row.Draft = row.Name;
        row.IsEditing = true;
    }

    [RelayCommand]
    private void Open(LabelRow row) => navigation.NavigateTo<LabelViewModel>(row.Id!.Value);

    public void Save(LabelRow row)
    {
        if (!row.IsEditing || session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var name = row.Draft.Trim();
        if (name.Length == 0 || name == row.Name)
        {
            Cancel(row);
            return;
        }

        // A taken name leaves the box open as it is: closing and reopening it would lose the focus, and
        // the lost focus would save the same name again.
        try
        {
            if (row.Id is { } label)
            {
                labels.Rename(folder, label, name);
            }
            else
            {
                labels.Create(folder, row.Parent, name);
            }
        }
        catch (LabelException taken) when (taken.Refusal is LabelRefusal.NameTaken)
        {
            notifications.Warning("Labels_ThatNameIsTaken".GetLocalized(name));
            return;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        row.IsEditing = false;
        Refresh();
    }

    public void Cancel(LabelRow row)
    {
        row.IsEditing = false;
        if (!row.IsSaved)
        {
            Rows.Remove(row);
            Counted();
        }
    }

    public Task MoveAsync(LabelRow row, Guid? parent) => guard.RunAsync(() => PlaceAsync(row, parent));

    [RelayCommand]
    private Task MoveTo(LabelRow row) => guard.RunAsync(async () =>
    {
        if (await dialogs.ChooseWhereAsync(row.Id!.Value) is { } place)
        {
            await PlaceAsync(row, place.Id);
        }
    });

    [RelayCommand]
    private Task Delete(LabelRow row) => guard.RunAsync(() => DeleteAsync(row));

    private void Draw(LabelRow row, int at)
    {
        StopEditing();
        row.IsEditing = true;
        Rows.Insert(at, row);
        Counted();
    }

    private void Counted()
    {
        IsEmpty = Rows.Count == 0 && Unreadable.Length == 0;
        OnPropertyChanged(nameof(HasRows));
    }

    private void StopEditing()
    {
        foreach (var editing in Rows.Where(row => row.IsEditing).ToArray())
        {
            Cancel(editing);
        }
    }

    // Into a label that already holds one of the same name, the two become one, which is asked first.
    // Onto itself, where it already is, or inside itself, a drop does nothing.
    private async Task PlaceAsync(LabelRow row, Guid? parent)
    {
        var label = row.Id!.Value;
        if (row.Parent == parent || session.Corpus?.Folder is not { } folder
            || _all.Any(use => use.Path.Deepest.Id == parent && use.Path.Holds(label)))
        {
            return;
        }

        try
        {
            if (_all.FirstOrDefault(use => use.Path.Deepest.ParentId == parent && use.Path.Deepest.Id != label
                && string.Equals(use.Path.Deepest.Name, row.Name, StringComparison.OrdinalIgnoreCase)) is { } same)
            {
                var reach = await Task.Run(() => labels.Reach(folder, label));
                var there = parent is null
                    ? "Labels_AlreadyAtTheTop".GetLocalized(row.Name)
                    : "Labels_AlreadyIn".GetLocalized(row.Name, same.Path.Steps[^2].Name);

                if (!await dialogs.ConfirmAsync(
                    there,
                    "Labels_WillMove".GetLocalized(Meetings(reach.Meetings), Corrections(reach.Corrections)),
                    "Labels_Merge".GetLocalized(),
                    "Common_Cancel".GetLocalized()))
                {
                    return;
                }
            }

            await Task.Run(() => labels.Move(folder, label, parent));
        }
        catch (LabelException deep) when (deep.Refusal is LabelRefusal.TooDeep)
        {
            notifications.Warning("Labels_TooDeep".GetLocalized());
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        Refresh();
    }

    // Says what goes with it before it goes: the labels inside it go too, and the meetings and the
    // corrections kept to it lose it, the corrections deleted by the database along with it.
    private async Task DeleteAsync(LabelRow row)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var label = row.Id!.Value;

        try
        {
            var reach = await Task.Run(() => labels.Reach(folder, label));
            var question = reach.Inside switch
            {
                0 => "Labels_DeleteThis".GetLocalized(row.Name),
                1 => "Labels_DeleteThisAndOne".GetLocalized(row.Name),
                _ => "Labels_DeleteThisAndMore".GetLocalized(row.Name, reach.Inside),
            };

            if (!await dialogs.ConfirmAsync(
                question,
                "Labels_RemovedFrom".GetLocalized(Meetings(reach.Meetings), Corrections(reach.Corrections)),
                "Meeting_Delete".GetLocalized(),
                "Common_Cancel".GetLocalized()))
            {
                return;
            }

            await Task.Run(() => labels.Delete(folder, label));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        Refresh();
    }

    private static string Meetings(int count) =>
        count == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(count);

    private static string Corrections(int count) =>
        count == 1 ? "Labels_OneCorrection".GetLocalized() : "Labels_CorrectionsCounted".GetLocalized(count);
}
