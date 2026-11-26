using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.ViewModels;

public sealed record PersonSuggestion(Guid Id, string Label);

public sealed partial class AddPersonDialogViewModel(AppSession session, PersonRenamer renamer, TimeProvider clock) : ObservableObject
{
    private IReadOnlyList<Node> _organizations = [];
    private Person? _correcting;
    private PeopleAround _around = new([], []);
    private IReadOnlySet<Guid> _notOffered = new HashSet<Guid>();

    public Guid? Made { get; set; }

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

    public void Prepare(OpenedOver openedOver, IReadOnlyList<Node> organizations, Person? correcting)
    {
        Made = null;
        Status = null;
        _organizations = organizations;
        _correcting = correcting;
        _notOffered = openedOver.NotOffered;
        _around = correcting is null ? ReadWhoIsAround(openedOver) : new([], []);

        Title = session.Text(correcting is null ? UiTexts.AddSomebody : UiTexts.AboutThisPerson);
        IsNewPerson = correcting is null;
        Year = null;
        OrganizationNames = [session.Text(UiTexts.NoOrganization), .. organizations.Select(node => node.Name)];
        OrganizationIndex = 0;
        Name = correcting?.DisplayName;
        Offer();
    }

    public bool Save()
    {
        var name = Name?.Trim();

        if (string.IsNullOrEmpty(name) || session.Corpus?.Folder is not { } folder)
        {
            return false;
        }

        try
        {
            Made = _correcting is { } correcting ? Rename(folder, correcting, name) : Add(folder, name);
            return Made is not null;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
            return false;
        }
    }

    partial void OnNameChanged(string? value) => Offer();

    partial void OnOrganizationIndexChanged(int value) => Offer();

    private PeopleAround ReadWhoIsAround(OpenedOver openedOver)
    {
        if (session.Corpus?.Folder is not { } folder)
        {
            return new([], []);
        }

        try
        {
            using var context = CorpusDatabase.OpenReadOnly(folder);
            return KnownPeople.Around(context, openedOver);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Status = session.Text(UiTexts.ThatDidNotGoThrough, refused.Message);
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

            foreach (var possible in WhoTheyMightBe.For(Name ?? string.Empty, _around.Known, organizations, _notOffered))
            {
                var theirs = _around.Known.Single(known => known.Person.Id == possible.Person.Id).Organizations;
                var organization =
                    _organizations.FirstOrDefault(node => theirs.Contains(node.Id) && organizations.Contains(node.Id))
                    ?? _organizations.FirstOrDefault(node => theirs.Contains(node.Id));

                Suggestions.Add(new PersonSuggestion(
                    possible.Person.Id,
                    organization is null
                        ? possible.Person.DisplayName
                        : session.Text(UiTexts.SomebodyAndWhereTheyBelong, possible.Person.DisplayName, organization.Name)));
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
            if (renamer.Rename(folder, correcting, name) is { } renamed)
            {
                return renamed.Id;
            }
        }
        catch (RenderException)
        {
            return correcting.Id;
        }

        Status = session.Text(UiTexts.ThatIsNoLongerHowItWas, correcting.DisplayName);
        return null;
    }

    private Guid Add(DirectoryInfo folder, string name)
    {
        using var context = CorpusDatabase.Open(folder);
        using var writing = context.Database.BeginTransaction();

        var human = new HumanLayer(context, clock);
        var person = human.Add(name);

        if (ChosenOrganization() is { } organization)
        {
            human.Join(person, organization, StartOfTheYear());
        }

        writing.Commit();
        return person.Id;
    }

    private UtcTimestamp? StartOfTheYear() =>
        int.TryParse(Year?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1 and <= 9999
            ? UtcTimestamp.From(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local))
            : null;
}
