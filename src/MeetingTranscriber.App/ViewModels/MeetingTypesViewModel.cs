using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

// A type in the list, or, with no Id, one being added.
public sealed partial class MeetingTypeRow(MeetingTypesViewModel screen, Guid? id, string name, int meetings) : ObservableObject, INamedInPlace
{
    public MeetingTypesViewModel Screen { get; } = screen;

    public Guid? Id { get; } = id;

    public string Name { get; } = name;

    public int Count { get; } = meetings;

    public string Tag => DisplayFormatter.Tagged(Name);

    public string Meetings => MeetingTypesViewModel.MeetingsText(Count);

    public bool IsSaved => Id is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    public partial bool IsEditing { get; set; }

    public bool IsShown => !IsEditing;

    [ObservableProperty]
    public partial string Draft { get; set; } = string.Empty;

    public string Actions => "Labels_WhatToDoWith".GetLocalized(Name);

    public string ActionsId => $"type-{Id}-actions";

    public string RenameId => $"type-{Id}-rename";

    public string DeleteId => $"type-{Id}-delete";

    public override string ToString() => Name;

    public void Rename() => Screen.RenameCommand.Execute(this);

    public Task SaveAsync() => Screen.SaveAsync(this);

    public void Cancel() => Screen.Cancel(this);
}

// Settings › Labels, its types: a flat list with the meetings of each. Adding and renaming happen in the
// row; renaming one to another's name makes them one, which is asked first.
public sealed partial class MeetingTypesViewModel(
    AppSession session,
    ILabelService labels,
    IDialogService dialogs,
    INavigationService navigation,
    INotificationService notifications,
    CommandGuard guard) : ObservableObject
{
    private IReadOnlyList<TypeUse> _all = [];

    public ObservableCollection<MeetingTypeRow> Rows { get; } = [];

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
                _all = labels.Types(folder);
            }
            catch (Exception unreadable) when (ScreenFailures.Reportable(unreadable))
            {
                Unreadable = "Common_ThatDidNotGoThrough".GetLocalized(unreadable.Message);
            }
        }

        Rows.Clear();
        foreach (var use in _all)
        {
            Rows.Add(new MeetingTypeRow(this, use.Id, use.Name, use.Meetings));
        }

        Counted();
    }

    [RelayCommand]
    private void Add()
    {
        StopEditing();
        Rows.Add(new MeetingTypeRow(this, null, string.Empty, 0) { IsEditing = true });
        Counted();
    }

    [RelayCommand]
    private void Rename(MeetingTypeRow row)
    {
        StopEditing();
        row.Draft = row.Name;
        row.IsEditing = true;
    }

    [RelayCommand]
    private void Open(MeetingTypeRow row) => navigation.NavigateTo<LabelViewModel>(row.Id!.Value);

    [RelayCommand]
    private Task Delete(MeetingTypeRow row) => guard.RunAsync(async () =>
    {
        if (session.Corpus?.Folder is not { } folder || !await dialogs.ConfirmAsync(
            "Labels_DeleteThis".GetLocalized(row.Name),
            "Types_RemovedFrom".GetLocalized(MeetingsText(row.Count)),
            "Meeting_Delete".GetLocalized(),
            "Common_Cancel".GetLocalized()))
        {
            return;
        }

        try
        {
            await Task.Run(() => labels.DeleteType(folder, row.Id!.Value));
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        Refresh();
    });

    // Called when the box loses the focus too, so a question asked here must not save twice: the row
    // stops editing before it is asked.
    public Task SaveAsync(MeetingTypeRow row) => guard.RunAsync(async () =>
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

        var same = _all.FirstOrDefault(use => use.Id != row.Id && string.Equals(use.Name, name, StringComparison.OrdinalIgnoreCase));
        if (same is not null && row.Id is null)
        {
            notifications.Warning("Types_ThatNameIsTaken".GetLocalized(same.Name));
            return;
        }

        row.IsEditing = false;

        try
        {
            if (row.Id is not { } type)
            {
                labels.CreateType(folder, name);
            }
            else if (same is null)
            {
                labels.RenameType(folder, type, name);
            }
            else if (await dialogs.ConfirmAsync(
                "Types_AlreadyExists".GetLocalized(same.Name),
                "Types_WillMerge".GetLocalized(MeetingsText(row.Count), row.Name, same.Name),
                "Labels_Merge".GetLocalized(),
                "Common_Cancel".GetLocalized()))
            {
                labels.RenameType(folder, type, name);
            }
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            notifications.Error("Common_ThatDidNotGoThrough".GetLocalized(refused.Message));
        }

        Refresh();
    });

    public void Cancel(MeetingTypeRow row)
    {
        row.IsEditing = false;
        if (!row.IsSaved)
        {
            Rows.Remove(row);
            Counted();
        }
    }

    internal static string MeetingsText(int meetings) =>
        meetings == 1 ? "Common_OneMeeting".GetLocalized() : "Common_MeetingsCounted".GetLocalized(meetings);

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
}
