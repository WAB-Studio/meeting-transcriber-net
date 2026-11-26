using System.Globalization;

using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace MeetingTranscriber.App.Views;

public sealed partial class AddPersonDialog : ContentDialog
{
    private UiLanguage _language;
    private CorpusFolder? _corpus;
    private IReadOnlyList<Node> _organizations = [];
    private Person? _correcting;
    private Guid? _made;
    private PeopleAround _around = new([], []);
    private IReadOnlySet<Guid> _notOffered = new HashSet<Guid>();

    public AddPersonDialog() => InitializeComponent();

    public string In(UiText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.In(_language);
    }

    public async Task<Guid?> AskAsync(
        CorpusFolder corpus,
        OpenedOver openedOver,
        UiLanguage language,
        XamlRoot over,
        IReadOnlyList<Node> organizations,
        Person? correcting)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(openedOver);
        ArgumentNullException.ThrowIfNull(organizations);

        _corpus = corpus;
        _language = language;

        Bindings.Update();

        _organizations = organizations;
        _correcting = correcting;
        _made = null;
        _around = new PeopleAround([], []);
        _notOffered = openedOver.NotOffered;
        SomebodyAlreadyHereList.Children.Clear();
        SomebodyAlreadyHereLine.Visibility = Visibility.Collapsed;

        Title = In(correcting is null ? UiTexts.AddSomebody : UiTexts.AboutThisPerson);
        TheirNameBox.Text = correcting?.DisplayName ?? string.Empty;
        TheirYearBox.Text = string.Empty;
        DialogueStatusText.Text = string.Empty;
        DialogueStatusText.Visibility = Visibility.Collapsed;

        IsPrimaryButtonEnabled = correcting is not null;

        var asking = correcting is null ? Visibility.Visible : Visibility.Collapsed;
        TheirOrganizationLine.Visibility = asking;
        TheirYearBox.Visibility = asking;

        TheirOrganization.ItemsSource = (string[])
        [
            In(UiTexts.NoOrganization),
            .. organizations.Select(node => node.Name),
        ];

        TheirOrganization.SelectedIndex = 0;

        if (correcting is null)
        {
            ReadWhoIsAround(openedOver);
        }

        if (XamlRoot is null)
        {
            XamlRoot = over;
        }

        if (over.Content is FrameworkElement root)
        {
            RequestedTheme = root.ActualTheme;
        }

        await ShowAsync();
        return _made;
    }

    private void OnTheirNameTyped(object sender, TextChangedEventArgs e)
    {
        IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(TheirNameBox.Text);
        OfferWhoTheyMightBe();
    }

    private void OnTheirOrganizationChosen(object sender, SelectionChangedEventArgs e) => OfferWhoTheyMightBe();

    private void ReadWhoIsAround(OpenedOver openedOver)
    {
        if (_corpus?.Folder is not { } folder)
        {
            return;
        }

        try
        {
            using var context = CorpusDatabase.OpenReadOnly(folder);
            _around = KnownPeople.Around(context, openedOver);
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say(TextLine.Says(UiTexts.ThatDidNotGoThrough, refused.Message));
        }
    }

    private void OfferWhoTheyMightBe()
    {
        SomebodyAlreadyHereList.Children.Clear();

        if (_correcting is not null)
        {
            SomebodyAlreadyHereLine.Visibility = Visibility.Collapsed;
            return;
        }

        var chosen = TheirOrganization.SelectedIndex - 1;
        IReadOnlyCollection<Guid> organizations = chosen >= 0 && chosen < _organizations.Count
            ? [.. _around.Organizations, _organizations[chosen].Id]
            : _around.Organizations;

        var offered = WhoTheyMightBe.For(TheirNameBox.Text ?? string.Empty, _around.Known, organizations, _notOffered);

        foreach (var possible in offered)
        {
            var theirs = _around.Known.Single(known => known.Person.Id == possible.Person.Id).Organizations;
            var organization =
                _organizations.FirstOrDefault(node => theirs.Contains(node.Id) && organizations.Contains(node.Id))
                ?? _organizations.FirstOrDefault(node => theirs.Contains(node.Id));

            var pill = new Button
            {
                Style = (Style)Application.Current.Resources["PillButton"],
                Content = organization is null
                    ? possible.Person.DisplayName
                    : TextLine.Says(UiTexts.SomebodyAndWhereTheyBelong, possible.Person.DisplayName, organization.Name)
                        .In(_language),
            };

            var person = possible.Person.Id;
            pill.Click += (_, _) => AnswerWith(person);
            SomebodyAlreadyHereList.Children.Add(pill);
        }

        SomebodyAlreadyHereLine.Visibility = offered.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AnswerWith(Guid person)
    {
        _made = person;
        IsPrimaryButtonEnabled = false;
        Hide();
    }

    private void OnSomebodyNamed(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        args.Cancel = !Commit();
    }

    private void OnTheirNameKey(object sender, KeyRoutedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.Key is not VirtualKey.Enter)
        {
            return;
        }

        e.Handled = true;

        if (IsPrimaryButtonEnabled && Commit())
        {
            IsPrimaryButtonEnabled = false;
            Hide();
        }
    }

    private bool Commit()
    {
        var name = (TheirNameBox.Text ?? string.Empty).Trim();

        if (name.Length == 0 || _corpus?.Folder is not { } folder)
        {
            return false;
        }

        try
        {
            if (_correcting is { } correcting)
            {
                Guid? made;
                try
                {
                    made = RenamingSomebody.Rename(folder, correcting, name, TimeProvider.System)?.Id;
                }
                catch (RenderException)
                {
                    made = correcting.Id;
                }

                if (made is null)
                {
                    Say(TextLine.Says(UiTexts.ThatIsNoLongerHowItWas, correcting.DisplayName));
                    return false;
                }

                _made = made;
                return true;
            }

            using var context = CorpusDatabase.Open(folder);
            using var writing = context.Database.BeginTransaction();

            var human = new HumanLayer(context, TimeProvider.System);
            var person = human.Add(name);

            var chosen = TheirOrganization.SelectedIndex - 1;
            var organization = chosen >= 0 && chosen < _organizations.Count ? _organizations[chosen] : null;

            if (organization is not null)
            {
                human.Join(person, organization, TheFirstOfTheYear(TheirYearBox.Text));
            }

            writing.Commit();
            _made = person.Id;
            return true;
        }
        catch (Exception refused) when (ScreenFailures.Reportable(refused))
        {
            Say(TextLine.Says(UiTexts.ThatDidNotGoThrough, refused.Message));
            return false;
        }
    }

    private void Say(TextLine line)
    {
        DialogueStatusText.Text = line.In(_language);
        DialogueStatusText.Visibility = Visibility.Visible;
    }

    private static UtcTimestamp? TheFirstOfTheYear(string? typed) =>
        int.TryParse((typed ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
        && year is >= 1 and <= 9999
            ? DisplayFormatter.TheStartOfTheYear(year)
            : null;
}
