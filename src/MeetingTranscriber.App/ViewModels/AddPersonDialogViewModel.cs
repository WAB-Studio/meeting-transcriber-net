using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed record PersonSuggestion(Guid Id, string Label);

public sealed partial class AddPersonDialogViewModel(AppSession session, IPersonDirectory people) : ObservableObject
{
    private Person? _correcting;
    private IReadOnlyList<PersonCandidate> _around = [];

    public Guid? Made { get; private set; }

    public ObservableCollection<PersonSuggestion> Suggestions { get; } = [];

    [ObservableProperty]
    public partial string? Title { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial string? Name { get; set; }

    [ObservableProperty]
    public partial bool HasSuggestions { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }

    public bool CanSave => !string.IsNullOrWhiteSpace(Name);

    public bool HasStatus => Status is not null;

    public void Prepare(PersonLookupContext openedOver, Person? correcting)
    {
        Made = null;
        Status = null;
        _correcting = correcting;
        _around = correcting is null ? ReadWhoIsAround(openedOver) : [];

        Title = correcting is null ? "AddPerson_AddSomebody".GetLocalized() : "AddPerson_AboutThisPerson".GetLocalized();
        Name = correcting?.DisplayName;
        Offer();
    }

    public void Choose(PersonSuggestion suggestion) => Made = suggestion.Id;

    public bool Save()
    {
        var name = Name?.Trim();

        if (string.IsNullOrEmpty(name) || session.Corpus?.Folder is not { } folder)
        {
            return false;
        }

        try
        {
            Made = _correcting is { } correcting ? Rename(folder, correcting, name) : people.Add(folder, name);
            return Made is not null;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return false;
        }
    }

    partial void OnNameChanged(string? value) => Offer();

    private IReadOnlyList<PersonCandidate> ReadWhoIsAround(PersonLookupContext openedOver)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return [];
        }

        try
        {
            return people.Around(folder, openedOver);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return [];
        }
    }

    private void Offer()
    {
        Suggestions.Clear();

        if (_correcting is null)
        {
            foreach (var possible in PersonMatcher.Match(Name ?? string.Empty, _around))
            {
                Suggestions.Add(new PersonSuggestion(possible.Person.Id, DisplayFormatter.Offered(possible.Person)));
            }
        }

        HasSuggestions = Suggestions.Count > 0;
    }

    private Guid? Rename(DirectoryInfo folder, Person correcting, string name)
    {
        try
        {
            if (people.Rename(folder, correcting, name) is { } renamed)
            {
                return renamed.Id;
            }
        }
        catch (RenderException)
        {
            // The rename landed; only some meetings still owe a render, which the next launch catches up.
            return correcting.Id;
        }

        Status = "Common_ThatIsNoLongerHowItWas".GetLocalized(correcting.DisplayName);
        return null;
    }
}
