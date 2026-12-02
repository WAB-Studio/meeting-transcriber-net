using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.App.ViewModels;

public sealed record PersonSuggestion(Guid Id, string Label);

public sealed partial class AddPersonDialogViewModel(AppSession session, IPersonDirectory people) : ObservableObject
{
    private IReadOnlyList<Node> _organizations = [];
    private Person? _correcting;
    private PeopleAround _around = new([], []);
    private IReadOnlySet<Guid> _notOffered = new HashSet<Guid>();

    public Guid? Made { get; private set; }

    public ObservableCollection<PersonSuggestion> Suggestions { get; } = [];

    [ObservableProperty]
    public partial string? Title { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial string? Name { get; set; }

    [ObservableProperty]
    public partial string? Year { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string>? OrganizationNames { get; private set; }

    [ObservableProperty]
    public partial int OrganizationIndex { get; set; }

    [ObservableProperty]
    public partial bool IsNewPerson { get; private set; }

    [ObservableProperty]
    public partial bool HasSuggestions { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; private set; }

    public bool CanSave => !string.IsNullOrWhiteSpace(Name);

    public bool HasStatus => Status is not null;

    public void Prepare(PersonLookupContext openedOver, IReadOnlyList<Node> organizations, Person? correcting)
    {
        Made = null;
        Status = null;
        _organizations = organizations;
        _correcting = correcting;
        _notOffered = openedOver.NotOffered;
        _around = correcting is null ? ReadWhoIsAround(openedOver) : new([], []);

        Title = correcting is null ? "Classify_AddSomebody".GetLocalized() : "Classify_AboutThisPerson".GetLocalized();
        IsNewPerson = correcting is null;
        Year = null;
        OrganizationNames = ["Classify_NoOrganization".GetLocalized(), .. organizations.Select(node => node.Name)];
        OrganizationIndex = 0;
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
            Made = _correcting is { } correcting ? Rename(folder, correcting, name) : people.Add(folder, name, ChosenOrganization(), StartOfTheYear());
            return Made is not null;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return false;
        }
    }

    partial void OnNameChanged(string? value) => Offer();

    partial void OnOrganizationIndexChanged(int value) => Offer();

    private PeopleAround ReadWhoIsAround(PersonLookupContext openedOver)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return new([], []);
        }

        try
        {
            return people.Around(folder, openedOver);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = "Common_ThatDidNotGoThrough".GetLocalized(refused.Message);
            return new([], []);
        }
    }

    private void Offer()
    {
        Suggestions.Clear();

        if (_correcting is null)
        {
            IReadOnlyCollection<Guid> organizations = ChosenOrganization() is { } chosen
                ? [.. _around.Organizations, chosen.Id]
                : _around.Organizations;

            foreach (var possible in PersonMatcher.Match(Name ?? string.Empty, _around.Known, organizations, _notOffered))
            {
                var theirs = _around.Known.Single(known => known.Person.Id == possible.Person.Id).Organizations;
                var organization =
                    _organizations.FirstOrDefault(node => theirs.Contains(node.Id) && organizations.Contains(node.Id))
                    ?? _organizations.FirstOrDefault(node => theirs.Contains(node.Id));

                Suggestions.Add(new PersonSuggestion(
                    possible.Person.Id,
                    organization is null
                        ? DisplayFormatter.Offered(possible.Person)
                        : "Classify_SomebodyAndWhereTheyBelong".GetLocalized(DisplayFormatter.Offered(possible.Person), organization.Name)));
            }
        }

        HasSuggestions = Suggestions.Count > 0;
    }

    private Node? ChosenOrganization() =>
        OrganizationIndex > 0 && OrganizationIndex <= _organizations.Count ? _organizations[OrganizationIndex - 1] : null;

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

    private UtcTimestamp? StartOfTheYear() =>
        int.TryParse(Year?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1 and <= 9999
            ? UtcTimestamp.From(new DateTimeOffset(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local)))
            : null;
}
