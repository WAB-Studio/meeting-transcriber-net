using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed record PersonRow(
    Guid Id,
    string Name,
    bool IsMe,
    string Meetings,
    LabelPickerViewModel Labels,
    IAsyncRelayCommand Rename,
    IAsyncRelayCommand Delete)
{
    public string Actions => "People_WhatToDoWith".GetLocalized(Name);

    public string ActionsId => $"person-{Id}-actions";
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
                // Set by hand, these come off and are added here; learned ones follow their meetings.
                var labels = picker();
                labels.For(new Labelled(listed.Person.Id, IsAPerson: true), listed.Manual, listed.Learned, Refresh);

                People.Add(new PersonRow(
                    listed.Person.Id,
                    listed.Person.DisplayName,
                    listed.Person.IsMe,
                    Meetings(listed.Meetings),
                    labels,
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
