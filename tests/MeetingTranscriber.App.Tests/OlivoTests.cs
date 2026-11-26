using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MeetingTranscriber.App.Tests;

public partial class OlivoTests
{
    private static readonly HashSet<string> PlatformBases =
    [
        "DefaultButtonStyle",
        "DefaultListViewItemStyle",
        "DefaultRadioButtonStyle",
        "DefaultTextBoxStyle",
    ];

    private const string CarriesAValueSpelt =
        "Background|BorderBrush|Color|CornerRadius|Fill|FontFamily|FontSize|Foreground|Stroke";

    private static readonly HashSet<string> CarriesAValue =
        [.. CarriesAValueSpelt.Split('|')];

    public static TheoryData<string> Screens() =>
        [.. AppSources.With(".xaml").Where(file => !IsTheDictionary(file)).Select(file => file.FullName)];

    [Fact]
    public void There_are_screens_to_check()
    {
        Screens().Count.ShouldBeGreaterThan(0);
        Olivo().Root.ShouldNotBeNull();
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void No_screen_chooses_a_colour_a_size_or_a_corner_of_its_own(string path)
    {
        var chosen = ChosenOn(XDocument.Load(path));

        chosen.ShouldBeEmpty(
            $"{Path.GetFileName(path)} chooses these on the screen instead of naming one of Olivo's, "
            + "or hands one to a binding, which this check cannot follow: " + string.Join("; ", chosen));
    }

    private static string[] ChosenOn(XDocument screen) =>
    [
        .. screen
            .Descendants()
            .SelectMany(Values)
            .Where(carried => !NamesAKey(carried.Value))
            .Select(carried => $"{carried.Property}=\"{carried.Value}\""),
    ];

    private static bool NamesAKey(string value)
    {
        var said = value.Trim();

        return Named().Match(said) is { Success: true } found
            && found.Index == 0
            && found.Length == said.Length;
    }

    private static XDocument Screen(string markup) =>
        XDocument.Parse($@"<Page xmlns=""{Presentation}"" xmlns:x=""{X}"">" + markup + "</Page>");

    [Fact]
    public void A_row_is_a_screen_and_not_a_fragment_standing_in_no_namespace()
    {
        Screen(@"<Style TargetType=""TextBlock""><Setter Property=""Opacity"" Value=""0.65"" /></Style>")
            .Descendants()
            .ShouldAllBe(element => element.Name.NamespaceName == Presentation);
    }

    public static TheoryData<string, bool> ChosenOrNamed() => new()
    {
        { @"<Grid Background=""#FCFCFB"" />", true },
        { @"<Style TargetType=""Button""><Setter Property=""Foreground"" Value=""#1C1B19"" /></Style>", true },
        { @"<Style TargetType=""Border""><Setter Property=""Border.Background"" Value=""#FCFCFB"" /></Style>", true },
        { @"<Style TargetType=""Button""><Setter Property=""Background""><Setter.Value>#FF112233</Setter.Value></Setter></Style>", true },
        { @"<Style TargetType=""Button""><Setter Property=""Background""><Setter.Value><StaticResource ResourceKey=""OliveBrush"" /></Setter.Value></Setter></Style>", false },
        { @"<Border><Border.Background><SolidColorBrush Color=""#FF445566"" /></Border.Background></Border>", true },
        { @"<Grid.Resources><SolidColorBrush x:Key=""MyOwnGrey"" Color=""#B9B5AC"" /></Grid.Resources>", true },
        { @"<Grid Background=""{x:Bind SomeBrushProperty}"" />", true },
        { @"<Grid Background=""{Binding SomeBrush}"" />", true },
        { @"<Grid Background=""{}{StaticResource PaperBrush}"" />", true },
        { @"<Grid Background=""{StaticResource PaperBrush}"" />", false },
        { @"<Style TargetType=""Button""><Setter Property=""Foreground"" Value=""{ThemeResource InkBrush}"" /></Style>", false },
        { @"<Grid Padding=""15,0,15,0"" />", false },
        { @"<Style TargetType=""Button""><Setter Property=""Padding"" Value=""15,0,15,0"" /></Style>", false },
    };

    [Theory]
    [MemberData(nameof(ChosenOrNamed))]
    public void A_value_a_screen_chose_is_told_from_a_key_it_named(string screen, bool chose) =>
        ChosenOn(Screen(screen)).Any().ShouldBe(chose, screen);

    [Theory]
    [MemberData(nameof(Screens))]
    public void No_screen_quietens_a_line_of_text_with_opacity(string path)
    {
        var faded = FadedIn(XDocument.Load(path));

        faded.ShouldBeEmpty(
            $"{Path.GetFileName(path)} quietens these with Opacity instead of naming one of the "
            + "three inks: " + string.Join("; ", faded));
    }

    private static string[] FadedIn(XDocument screen) =>
    [
        .. screen
            .Descendants()
            .Where(element => element.Name.LocalName == "TextBlock"
                || (string?)element.Attribute("TargetType") == "TextBlock")
            .Where(element => element.Attribute("Opacity") is not null
                || SettersOf(element).Any(setter => (string?)setter.Attribute("Property") == "Opacity"))
            .Select(element => element.Name.LocalName),
    ];

    private static IEnumerable<XElement> SettersOf(XElement style) => style
        .Elements()
        .SelectMany(child => child.Name.LocalName == "Style.Setters" ? child.Elements() : [child])
        .Where(child => child.Name.LocalName == "Setter");

    private static XElement StyleNamed(string key) => Olivo()
        .Descendants()
        .Where(element => element.Name.LocalName == "Style")
        .SingleOrDefault(element => (string?)element.Attribute(XName.Get("Key", X)) == key)
        ?? throw new InvalidOperationException($"Olivo.xaml declares no style x:Key=\"{key}\".");

    [Fact]
    public void A_pill_you_press_is_the_shape_of_a_pill()
    {
        var pill = SettersOf(StyleNamed("Pill")).ToDictionary(
            setter => (string?)setter.Attribute("Property") ?? string.Empty,
            ValueOf,
            StringComparer.Ordinal);

        var pillButton = SettersOf(StyleNamed("PillButton")).ToDictionary(
            setter => (string?)setter.Attribute("Property") ?? string.Empty,
            ValueOf,
            StringComparer.Ordinal);

        var shared = pill.Keys.Intersect(pillButton.Keys, StringComparer.Ordinal).ToArray();

        shared.ShouldNotBeEmpty();

        foreach (var property in shared)
        {
            pillButton[property].ShouldBe(pill[property], property);
        }
    }

    public static TheoryData<string, bool> QuietenedOrNot() => new()
    {
        { @"<TextBlock Opacity=""0.65"" />", true },
        { @"<Style TargetType=""TextBlock""><Setter Property=""Opacity"" Value=""0.65"" /></Style>", true },
        {
            @"<Style TargetType=""TextBlock""><Style.Setters>"
            + @"<Setter Property=""Opacity"" Value=""0.65"" /></Style.Setters></Style>",
            true
        },
        { @"<Border Opacity=""0.62"" />", false },
        { @"<Style TargetType=""Border""><Setter Property=""Opacity"" Value=""0.62"" /></Style>", false },
        { @"<TextBlock Text=""Hola"" />", false },
    };

    [Theory]
    [MemberData(nameof(QuietenedOrNot))]
    public void A_line_of_text_quietened_is_told_from_a_card_that_may_be(string screen, bool quietens) =>
        FadedIn(Screen(screen)).Any().ShouldBe(quietens, screen);

    public static TheoryData<string> CodeBehind() =>
        [.. AppSources.With(".cs").Select(file => file.FullName)];

    [Theory]
    [MemberData(nameof(CodeBehind))]
    public void No_code_behind_chooses_a_colour_or_a_size_of_its_own(string path)
    {
        var chosen = ChosenIn(File.ReadAllText(path));

        chosen.ShouldBeEmpty(
            $"{Path.GetFileName(path)} chooses these in code instead of naming one of Olivo's: "
            + string.Join("; ", chosen));
    }

    private static string[] ChosenIn(string source) =>
    [
        .. ValueInCode()
            .Matches(source)
            .Where(match => !SourceLines.StandsInACommentedLine(source, match.Index))
            .Select(match => $"line {SourceLines.LineOf(source, match.Index)}: {match.Value.Trim()}"),
    ];

    public static TheoryData<string, bool> WrittenOrNamedInCode() => new()
    {
        { @"Glyph.FontSize = 14;", true },
        { @"var brush = new SolidColorBrush(Colors.Red);", true },
        { @"var brush = new SolidColorBrush { Color = chosen };", true },
        { @"var c = ColorHelper.FromArgb(255, 28, 27, 25);", true },
        { @"b.Setters.Add(new Setter(TextBlock.FontSizeProperty, 14));", true },
        { @"b.Setters.Add(new Setter(Control.BackgroundProperty, ""#1C1B19""));", true },
        { @"b.Setters.Add(new Setter { Property = TextBlock.FontSizeProperty, Value = 14 });", true },
        { @"Glyph.FontSize = Sized(""DataSize"");", false },
        { @"var style = Chrome(""TrackSegment"");", false },
        { @"b.Setters.Add(new Setter(TextBlock.FontSizeProperty, Sized(""DataSize"")));", false },
        { @"b.Setters.Add(new Setter(Control.ForegroundProperty, Chrome(""LevelInInk"")));", false },
        {
            @"b.Setters.Add(new Setter(Control.ForegroundProperty, "
            + @"(Brush)Application.Current.Resources[""InkBrush""]));",
            false
        },
        { @"b.Setters.Add(new Setter { Property = Control.ForegroundProperty, Value = Chrome(""x"") });", false },
        { @"x.Padding = new Thickness(15, 0, 15, 0);", false },
        { @"// Glyph.FontSize = 14;", false },
    };

    [Theory]
    [MemberData(nameof(WrittenOrNamedInCode))]
    public void A_value_written_into_code_is_told_from_a_key_it_named(string line, bool wrote) =>
        ChosenIn(line).Any().ShouldBe(wrote, line);

    [Fact]
    public void Every_property_that_carries_a_value_is_watched_where_a_Setter_is_built_in_code()
    {
        foreach (var property in CarriesAValue)
        {
            ChosenIn($@"b.Setters.Add(new Setter(Control.{property}Property, ""x""));")
                .ShouldNotBeEmpty(
                    $"{property} is watched on a screen and nothing watches it where a screen builds "
                    + "a Setter in code, so the two sides have come apart.");
        }
    }

    [Theory]
    [MemberData(nameof(CodeBehind))]
    public void Every_resource_the_code_behind_asks_for_by_name_exists(string path)
    {
        var source = File.ReadAllText(path);

        var reachable = Keys(Olivo());
        var markup = new FileInfo(Path.ChangeExtension(path, null));

        if (markup.Exists && markup.Extension.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
        {
            reachable.UnionWith(Keys(XDocument.Load(markup.FullName)));
        }

        var missing = KeyInCode()
            .Matches(source)
            .Select(match => match.Groups["key"].Value)
            .Where(key => !reachable.Contains(key))
            .Distinct()
            .ToArray();

        missing.ShouldBeEmpty(
            $"{Path.GetFileName(path)} asks for resources that are neither Olivo's nor its own "
            + "screen's, so nothing defines them and the lookup throws on the UI thread: "
            + string.Join("; ", missing));
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void Every_resource_a_screen_names_is_one_that_exists(string path)
    {
        var missing = NamedButUndefinedIn(XDocument.Load(path), Keys(Olivo()));

        missing.ShouldBeEmpty(
            $"{Path.GetFileName(path)} names resources that are neither its own nor Olivo's, so "
            + "they are the platform's and the screen is not drawn from one visual system: "
            + string.Join("; ", missing));
    }

    private static string[] NamedButUndefinedIn(XDocument screen, IReadOnlySet<string> elsewhere)
    {
        var itsOwn = Keys(screen);

        return [.. screen
            .Descendants()
            .SelectMany(element => element.Attributes().Select(attribute => attribute.Value))
            .SelectMany(value => Named().Matches(value).Select(match => match.Groups["key"].Value))
            .Where(key => !itsOwn.Contains(key) && !elsewhere.Contains(key))
            .Distinct()];
    }

    public static TheoryData<string, string[]> NamesOrDefines() => new()
    {
        {
            @"<Style TargetType=""TextBlock"">"
            + @"<Setter Property=""Foreground"" Value=""{StaticResource Nope}"" /></Style>",
            ["Nope"]
        },
        { @"<Grid Background=""{StaticResource Nope}"" />", ["Nope"] },
        { @"<Grid Background=""{ThemeResource Nope}"" />", ["Nope"] },
        {
            @"<Grid><Grid.Resources><SolidColorBrush x:Key=""Mine"" Color=""#B9B5AC"" /></Grid.Resources>"
            + @"<Border Background=""{StaticResource Mine}"" /></Grid>",
            []
        },
        { @"<Button Style=""{StaticResource DefaultButtonStyle}"" />", [] },
    };

    [Theory]
    [MemberData(nameof(NamesOrDefines))]
    public void A_key_a_screen_names_without_defining_is_found_however_it_was_written(
        string screen, string[] missing) =>
        NamedButUndefinedIn(Screen(screen), new HashSet<string>(StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray()
            .ShouldBe(missing, screen);

    [Fact]
    public void The_dictionary_carries_every_colour_the_design_names_at_the_value_it_names()
    {
        var page = Palette();
        page.Count.ShouldBe(
            15,
            "docs/design.md §Colour's thirteen rows and §Controls' two are the fifteen this reads.");

        var light = Brushes("Default");
        var dark = Brushes("Dark");

        foreach (var (key, (lightValue, darkValue)) in page)
        {
            light.ShouldContainKey(
                key, $"docs/design.md names {key} and Olivo.xaml does not define it in Default.");
            dark.ShouldContainKey(
                key, $"docs/design.md names {key} and Olivo.xaml does not define it in Dark.");
            light[key].ShouldBe(
                lightValue,
                $"{key} is {lightValue} on docs/design.md and {light[key]} in Olivo.xaml's Default. "
                + "That page is the authority, so the dictionary is what is wrong.");
            dark[key].ShouldBe(
                darkValue,
                $"{key} is {darkValue} in the Dark column of docs/design.md and {dark[key]} in "
                + "Olivo.xaml's Dark. That page is the authority, so the dictionary is what is wrong.");
        }
    }

    [Fact]
    public void Both_themes_carry_the_same_brushes_and_nothing_else_is_a_brush()
    {
        var light = Brushes("Default").Keys.Order(StringComparer.Ordinal).ToArray();
        var dark = Brushes("Dark").Keys.Order(StringComparer.Ordinal).ToArray();

        light.ShouldNotBeEmpty();
        dark.ShouldBe(
            light,
            "Default and Dark must hold the same keys: a brush with no Dark value is a lookup that "
            + "fails when Windows is dark, and one with no Default value fails in every other theme.");

        var outside = Olivo()
            .Descendants()
            .Where(element => element.Name.LocalName == "SolidColorBrush")
            .Where(brush => !brush.Ancestors().Any(
                ancestor => ancestor.Name.LocalName == "ResourceDictionary.ThemeDictionaries"))
            .Select(brush => (string?)brush.Attribute(XName.Get("Key", X)) ?? "(unkeyed)")
            .ToArray();

        outside.ShouldBeEmpty(
            "These brushes stand outside ThemeDictionaries, so they have one value in both themes: "
            + string.Join("; ", outside));
    }

    private static HashSet<string> ThemeKeys() =>
        [.. Themes.SelectMany(theme => Brushes(theme).Keys)];

    [Theory]
    [MemberData(nameof(AllXaml))]
    public void No_screen_names_a_brush_that_cannot_follow_the_theme(string path)
    {
        var staying = NamedToStay(XDocument.Load(path), ThemeKeys());

        staying.ShouldBeEmpty(
            $"{Path.GetFileName(path)} names these with StaticResource, which resolves once, when the "
            + "window loads, and so stays in the theme it loaded in. A brush is a ThemeResource: "
            + string.Join("; ", staying));
    }

    public static TheoryData<string> AllXaml() =>
        [.. AppSources.With(".xaml").Select(file => file.FullName)];

    private static string[] NamedToStay(XDocument document, IReadOnlySet<string> themed) =>
    [
        .. document
            .Descendants()
            .SelectMany(element => element.Attributes().Select(attribute => attribute.Value)
                .Concat(element.Nodes().OfType<XText>().Select(text => text.Value)))
            .SelectMany(value => StaticallyNamed().Matches(value).Select(match => match.Groups["key"].Value))
            .Where(themed.Contains)
            .Distinct(),
    ];

    public static TheoryData<string, bool> StayingOrFollowing() => new()
    {
        { @"<Grid Background=""{StaticResource PaperBrush}"" />", true },
        { @"<Grid Background=""{ThemeResource PaperBrush}"" />", false },
        { @"<TextBlock Style=""{StaticResource BodyText}"" />", false },
    };

    [Theory]
    [MemberData(nameof(StayingOrFollowing))]
    public void A_brush_named_to_stay_is_told_from_one_named_to_follow(string screen, bool stays) =>
        NamedToStay(Screen(screen), new HashSet<string>(StringComparer.Ordinal) { "PaperBrush" })
            .Any()
            .ShouldBe(stays, screen);

    [Theory]
    [MemberData(nameof(CodeBehind))]
    public void No_code_behind_resolves_a_brush_by_name(string path)
    {
        var resolved = BrushesResolvedIn(File.ReadAllText(path));

        resolved.ShouldBeEmpty(
            $"{Path.GetFileName(path)} resolves a brush in code, and a brush resolved in code stays "
            + "the theme it was resolved in. Take a style declared in the screen's own markup, whose "
            + "setters are ThemeResource: " + string.Join("; ", resolved));
    }

    private static string[] BrushesResolvedIn(string source) =>
    [
        .. BrushLookedUp()
            .Matches(source)
            .Where(match => !SourceLines.StandsInACommentedLine(source, match.Index))
            .Select(match => $"line {SourceLines.LineOf(source, match.Index)}: {match.Value.Trim()}"),
    ];

    public static TheoryData<string, bool> LookedUpOrNot() => new()
    {
        { @"Level.Foreground = Painted(""InkBrush"");", true },
        { @"var b = (Brush)Application.Current.Resources[""InkBrush""];", true },
        { @"var b = (Brush)Resources[key];", true },
        { @"var b = Application.Current.Resources[""InkBrush""] as Brush;", true },
        { @"Level.Style = Chrome(""LevelInInk"");", false },
        { @"// Level.Foreground = Painted(""InkBrush"");", false },
    };

    [Theory]
    [MemberData(nameof(LookedUpOrNot))]
    public void A_brush_looked_up_in_code_is_told_from_a_style_taken(string line, bool resolves) =>
        BrushesResolvedIn(line).Any().ShouldBe(resolves, line);

    [Fact]
    public void The_page_sanctions_no_colour_a_screen_could_not_write()
    {
        var page = ColoursOnThePage();
        var dictionary = ColoursInTheDictionary();

        page.ShouldNotBeEmpty("Nothing on docs/design.md read as a colour, so this check is blind.");

        var odd = page.Concat(dictionary)
            .Where(colour => colour.Length != 7)
            .Order(StringComparer.Ordinal)
            .ToArray();

        odd.ShouldBeEmpty(
            "docs/design.md and Olivo.xaml write colours as six digits and these are not, so the "
            + "two sides cannot be compared as written: " + string.Join("; ", odd));

        var loose = page
            .Except(dictionary)
            .Except(Waiting())
            .Order(StringComparer.Ordinal)
            .ToArray();

        loose.ShouldBeEmpty(
            "docs/design.md writes these and no brush in Olivo.xaml carries them, so the page is "
            + "telling a screen to draw a colour the guard refuses. Either a brush settles it or "
            + "§Colour holds it as decided and not yet a key: " + string.Join("; ", loose));
    }

    [Fact]
    public void Nothing_waits_for_a_key_it_already_has()
    {
        var settled = Waiting()
            .Intersect(ColoursInTheDictionary())
            .Order(StringComparer.Ordinal)
            .ToArray();

        settled.ShouldBeEmpty(
            "§Colour holds these as decided and not yet a key and Olivo.xaml already carries them, "
            + "so the row belongs in the colour table and not in that one: "
            + string.Join("; ", settled));
    }

    public static TheoryData<string, string[]> WaitsOrIsSettled() => new()
    {
        { $"{WaitingSection}\n\n| `#A0567A` | the second speaker |\n", ["#A0567A"] },
        { $"{WaitingSection}\n\n| `#a0567a` | the second speaker |\n", ["#A0567A"] },
        { $"{WaitingSection}\n\n| Segundo | `#A0567A` | a dot | `SecondSpeakerBrush` |\n", [] },
        { $"{WaitingSection}\n\n| Second | `#A0567A` |\n", [] },
        { $"{WaitingSection}\n\nthe second speaker is `#A0567A` and nobody keyed it\n", [] },
        { $"{WaitingSection}\n\n## Type\n\n| `#A0567A` | the second speaker |\n", [] },
    };

    [Theory]
    [MemberData(nameof(WaitsOrIsSettled))]
    public void A_value_waiting_for_a_key_is_told_from_one_that_has_one(string page, string[] waits) =>
        WaitingIn(page).Order(StringComparer.Ordinal).ToArray().ShouldBe(waits, page);

    [Fact]
    public void A_page_with_nowhere_to_wait_is_loud_rather_than_permissive()
    {
        Should.Throw<ShouldAssertException>(
            () => WaitingIn("## Colour\n\n| `#A0567A` | the second speaker |\n"));
    }

    [Fact]
    public void Every_key_in_the_dictionary_is_one_a_screen_reaches()
    {
        var settledByThePage = Palette().Keys;

        var theThemes = Themes.ToHashSet(StringComparer.Ordinal);

        var reached = Reached();

        var orphans = Keys(Olivo())
            .Except(PlatformBases)
            .Except(PlatformAccent)
            .Except(settledByThePage)
            .Except(theThemes)
            .Where(key => !reached.Contains(key))
            .Order(StringComparer.Ordinal)
            .ToArray();

        orphans.ShouldBeEmpty(
            "Olivo defines these and no screen names them, so the screen that needs one has not "
            + "been built and it is not settled: " + string.Join("; ", orphans));
    }

    private static HashSet<string> Reached()
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in AppSources.With(".xaml").Concat(AppSources.With(".cs")))
        {
            var source = File.ReadAllText(file.FullName);

            if (IsTheDictionary(file))
            {
                source = Defines().Replace(source, string.Empty);
            }

            foreach (Match found in Named().Matches(source))
            {
                reached.Add(found.Groups["key"].Value);
            }

            foreach (Match found in KeyInCode().Matches(source))
            {
                reached.Add(found.Groups["key"].Value);
            }
        }

        return reached;
    }

    [Fact]
    public void The_dictionary_names_no_word_anybody_reads()
    {
        var words = Olivo()
            .Descendants()
            .Where(element => element.Name.LocalName is "String" or "TextBlock")
            .Where(Says)
            .Select(element => $"<{element.Name.LocalName}>")
            .ToArray();

        words.ShouldBeEmpty(
            "Olivo.xaml holds words rather than values: " + string.Join("; ", words));
    }

    public static TheoryData<string, bool> WordsOrValues() => new()
    {
        { """<TextBlock Text="Elegí un idioma" />""", true },
        { """<TextBlock>Elegí un idioma</TextBlock>""", true },
        { """<TextBlock><Run Text="Elegí un idioma" /></TextBlock>""", true },
        { """<TextBlock Text="{}Elegí un idioma" />""", true },
        { """<TextBlock Text="{TemplateBinding PlaceholderText}" />""", false },
        { """<TextBlock><Run Text="{TemplateBinding PlaceholderText}" /></TextBlock>""", false },
    };

    [Theory]
    [MemberData(nameof(WordsOrValues))]
    public void A_word_is_told_from_a_value_however_it_was_written(string written, bool isAWord) =>
        Says(XElement.Parse(written)).ShouldBe(isAWord, written);

    [Fact]
    public void The_dictionary_settles_no_word_a_person_reads_through_a_style()
    {
        var settled = SettledIn(Olivo());

        settled.ShouldBeEmpty(
            "Olivo.xaml settles these onto every screen wearing the style, so whatever they say is in "
            + "one language: " + string.Join("; ", settled));
    }

    private static string[] SettledIn(XDocument dictionary) =>
    [
        .. dictionary
            .Descendants()
            .SelectMany(element => SetBy(element, Reads)
                .Select(set => (On: element, set.Property, set.Value)))
            .Where(found => !PassesThrough(found.Value))
            .Select(found => $"{At(found.On)}{found.Property}=\"{found.Value}\""),
    ];

    private static readonly string[] WordsSettledThroughAStyle =
    [
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""Sin nombre"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""Content"" Value=""Guardar"" /></Style>",
        @"<Style TargetType=""ComboBox""><Setter Property=""Header"" Value=""Micrófono"" /></Style>",
        @"<Style TargetType=""ComboBox""><Setter Property=""Description"" Value=""El micrófono que graba tu voz"" /></Style>",
        @"<Style TargetType=""ComboBox""><Setter Property=""PlaceholderText"" Value=""Elegí un micrófono"" /></Style>",
        @"<Style TargetType=""ContentDialog""><Setter Property=""Title"" Value=""Reuniones"" /></Style>",
        @"<Style TargetType=""ContentDialog""><Setter Property=""PrimaryButtonText"" Value=""Sí, borrar"" /></Style>",
        @"<Style TargetType=""ContentDialog""><Setter Property=""SecondaryButtonText"" Value=""Cancelar"" /></Style>",
        @"<Style TargetType=""ContentDialog""><Setter Property=""CloseButtonText"" Value=""Cerrar"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""ToolTipService.ToolTip"" Value=""Grabar"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""AutomationProperties.Name"" Value=""Grabar"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""AutomationProperties.HelpText"" Value=""Empieza a grabar"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""AutomationProperties.FullDescription"" Value=""Empieza a grabar la reunión"" /></Style>",
        @"<Style TargetType=""ListView""><Setter Property=""AutomationProperties.ItemStatus"" Value=""Grabando"" /></Style>",
        @"<Style TargetType=""ListView""><Setter Property=""AutomationProperties.ItemType"" Value=""Reunión"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""AutomationProperties.LocalizedControlType"" Value=""botón"" /></Style>",
        @"<Style TargetType=""Grid""><Setter Property=""AutomationProperties.LocalizedLandmarkType"" Value=""barra"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""AutomationProperties.AcceleratorKey"" Value=""Control+G"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""AutomationProperties.AccessKey"" Value=""G"" /></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""TextBlock.Text"" Value=""Sin nombre"" /></Style>",
        @"<Style TargetType=""TextBlock""><Style.Setters><Setter Property=""Text"" Value=""Sin nombre"" /></Style.Setters></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text""><Setter.Value>Sin nombre</Setter.Value></Setter></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text""><Setter.Value><x:String>Sin nombre</x:String></Setter.Value></Setter></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""{}{TemplateBinding PlaceholderText}"" /></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""{Binding TheirName}"" /></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""{x:Bind TheOtherSide}"" /></Style>",
    ];

    public static TheoryData<string> AWordSettledThroughAStyle() => [.. WordsSettledThroughAStyle];

    public static TheoryData<string> AValueAStylePassesThrough() =>
    [
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""{TemplateBinding PlaceholderText}"" /></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""{StaticResource Greeting}"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""CornerRadius"" Value=""4"" /></Style>",
        @"<Style TargetType=""Button""><Setter Property=""Content""><Setter.Value><Border /></Setter.Value></Setter></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""{ThemeResource Greeting}"" /></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text"" Value=""   "" /></Style>",
        @"<Style TargetType=""TextBlock""><Setter Property=""Text""><Setter.Value>   </Setter.Value></Setter></Style>",
        @"<TextBlock Text=""Sin nombre"" />",
    ];

    [Theory]
    [MemberData(nameof(AWordSettledThroughAStyle))]
    public void A_word_settled_through_a_style_is_found_however_it_was_written(string row) =>
        SettledIn(Screen(row)).ShouldNotBeEmpty(
            "this puts a word on every screen wearing the style and nothing found it: " + row);

    [Theory]
    [MemberData(nameof(AValueAStylePassesThrough))]
    public void A_value_a_style_passes_through_is_left_alone(string row) =>
        SettledIn(Screen(row)).ShouldBeEmpty(
            "this settles no word of its own and it was reported anyway: " + row);

    [Fact]
    public void Every_property_a_person_reads_is_caught_by_a_setter_row()
    {
        var caught = WordsSettledThroughAStyle
            .SelectMany(row => Screen(row).Descendants())
            .SelectMany(element => SetBy(element, Reads))
            .Select(set => set.Property)
            .ToHashSet(StringComparer.Ordinal);

        var unpinned = Reads
            .Where(name => !caught.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToArray();

        unpinned.ShouldBeEmpty(
            "these are properties a person reads and no row above settles one, so this check could "
            + "stop reading it and the suite would stay green: " + string.Join("; ", unpinned));
    }

    [Fact]
    public void Both_fonts_are_in_the_package_with_the_licence_that_lets_them_be()
    {
        foreach (var shipped in new[]
        {
            "SpaceGrotesk.ttf",
            "JetBrainsMono.ttf",
            "SpaceGrotesk-OFL.txt",
            "JetBrainsMono-OFL.txt",
        })
        {
            var file = AppSources.At(Path.Combine("MeetingTranscriber.App", "Assets", "Fonts", shipped));

            file.Exists.ShouldBeTrue($"{shipped} is not there, so the package does not carry it.");
            file.Length.ShouldBeGreaterThan(0, $"{shipped} is empty.");

            Project().ShouldContain(
                $"Assets\\Fonts\\{shipped}",
                Case.Sensitive,
                $"{shipped} is on disk but is not Content, so it is not inside the package.");
        }

        var faces = Olivo()
            .Descendants()
            .Where(element => element.Name.LocalName == "FontFamily")
            .Select(element => element.Value)
            .ToArray();

        faces.Length.ShouldBe(2, "Olivo has two faces: one for text and one for numbers.");
        faces.ShouldAllBe(face => face.StartsWith("ms-appx:///Assets/Fonts/", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_eases_both_ways_and_nothing_bounces()
    {
        var wrong = AppSources.With(".cs")
            .Concat(AppSources.With(".xaml"))
            .SelectMany(file => Findings(file, File.ReadAllText(file.FullName)))
            .ToArray();

        wrong.ShouldBeEmpty(
            "These ease both ways, bounce or overshoot, and docs/design.md §What moves allows "
            + "none of the three: " + string.Join("; ", wrong));
    }

    private static IEnumerable<string> Findings(FileInfo file, string source) => EasesBothWays()
        .Matches(source)
        .Where(match => !SourceLines.StandsInACommentedLine(source, match.Index))
        .Select(match => $"{file.Name} line {SourceLines.LineOf(source, match.Index)}: {match.Value}");

    private static string Page() => File.ReadAllText(
        AppSources.At(Path.Combine("..", "docs", "design.md")).FullName);

    private static Dictionary<string, (string Light, string Dark)> Palette() => PaletteRow()
        .Matches(Page())
        .ToDictionary(
            row => row.Groups["key"].Value,
            row => (row.Groups["value"].Value, row.Groups["dark"].Value),
            StringComparer.Ordinal);

    private static HashSet<string> ColoursOnThePage() => Colours(Page());

    private static readonly string[] PlatformAccent =
    [
        "SystemAccentColor",
        "SystemAccentColorLight1",
        "SystemAccentColorLight2",
        "SystemAccentColorLight3",
        "SystemAccentColorDark1",
        "SystemAccentColorDark2",
        "SystemAccentColorDark3",
    ];

    private static readonly string[] Themes = ["Default", "Dark"];

    private static HashSet<string> ColoursInTheDictionary() =>
    [
        .. Themes.SelectMany(theme => Brushes(theme).Values).Select(value => value.ToUpperInvariant()),
    ];

    private static XElement ThemeDictionary(string theme) => Olivo()
        .Descendants()
        .Where(element => element.Name.LocalName == "ResourceDictionary"
            && (string?)element.Attribute(XName.Get("Key", X)) == theme
            && element.Parent?.Name.LocalName == "ResourceDictionary.ThemeDictionaries")
        .SingleOrDefault()
        ?? throw new InvalidOperationException($"Olivo.xaml has no ThemeDictionaries entry keyed \"{theme}\".");

    private static Dictionary<string, string> Brushes(string theme) => ThemeDictionary(theme)
        .Elements()
        .Where(element => element.Name.LocalName == "SolidColorBrush")
        .ToDictionary(
            brush => (string?)brush.Attribute(XName.Get("Key", X)) ?? string.Empty,
            brush => (string?)brush.Attribute("Color") ?? string.Empty,
            StringComparer.Ordinal);

    private static HashSet<string> Waiting() => WaitingIn(Page());

    private static HashSet<string> WaitingIn(string page)
    {
        var lines = page.ReplaceLineEndings("\n").Split('\n');
        var opens = Array.FindIndex(lines, line => line.StartsWith(WaitingSection, StringComparison.Ordinal));

        opens.ShouldBeGreaterThanOrEqualTo(
            0,
            $"docs/design.md has no '{WaitingSection}' heading, so there is nowhere a colour with no "
            + "brush behind it may stand and this check would pass over every one of them.");

        var body = lines
            .Skip(opens + 1)
            .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal));

        return [.. body
            .Select(line => WaitingRow().Match(line))
            .Where(row => row.Success)
            .Select(row => row.Groups["value"].Value.ToUpperInvariant())];
    }

    private static HashSet<string> Colours(string source) =>
    [
        .. Hex().Matches(source).Select(found => found.Value.ToUpperInvariant()),
    ];

    private const string WaitingSection = "### Decided, and not yet a key";

    private static bool Says(XElement element) =>
        element.DescendantNodesAndSelf().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))
        || element.DescendantsAndSelf()
            .Select(inline => (string?)inline.Attribute("Text"))
            .OfType<string>()
            .Any(said => !PassesThrough(said));

    private static bool PassesThrough(string value)
    {
        var said = value.Trim();

        return said.StartsWith('{')
            && HandedOn().Match(said) is { Success: true } found
            && found.Index == 0
            && found.Length == said.Length;
    }

    [GeneratedRegex(@"\{(?:TemplateBinding|StaticResource|ThemeResource)\s+[^}]+\}")]
    private static partial Regex HandedOn();

    private static string? ValueOf(XElement setter)
    {
        var written = (string?)setter.Attribute("Value")
            ?? setter.Elements()
                .FirstOrDefault(child => child.Name.LocalName == "Setter.Value")
                ?.Value;

        return string.IsNullOrWhiteSpace(written) ? null : written.Trim();
    }

    internal static bool IsOneOf(string property, IReadOnlySet<string> properties) =>
        properties.Contains(property)
        || properties.Contains(property[(property.LastIndexOf('.') + 1)..]);

    private static IEnumerable<(string Property, string Value)> SetBy(
        XElement element, IReadOnlySet<string> properties)
    {
        if (element.Name.LocalName == "Setter"
            && (string?)element.Attribute("Property") is { } property
            && IsOneOf(property, properties)
            && ValueOf(element) is { } value)
        {
            yield return (property, value);
        }
    }

    private static HashSet<string> Keys(XDocument document) =>
    [
        .. document
            .Descendants()
            .Select(element => (string?)element.Attribute(XName.Get("Key", X)))
            .OfType<string>(),
        .. PlatformBases,
    ];

    private static IEnumerable<(string Property, string Value)> Values(XElement element)
    {
        foreach (var attribute in element.Attributes().Where(a => CarriesAValue.Contains(a.Name.LocalName)))
        {
            yield return (attribute.Name.LocalName, attribute.Value);
        }

        foreach (var set in SetBy(element, CarriesAValue))
        {
            yield return set;
        }
    }

    [Fact]
    public void Every_press_answers_a_passing_cursor_at_once()
    {
        foreach (var key in new[] { "OlivoButtonTemplate", "PrincipalActTemplate" })
        {
            var template = Olivo()
                .Descendants()
                .Single(element => element.Name.LocalName == "ControlTemplate"
                    && (string?)element.Attribute(XName.Get("Key", X)) == key);

            var pointerOver = template
                .Descendants()
                .Single(element => element.Name.LocalName == "VisualState"
                    && (string?)element.Attribute(XName.Get("Name", X)) == "PointerOver");

            pointerOver.Descendants()
                .Where(setter => setter.Name.LocalName == "Setter"
                    && ((string?)setter.Attribute("Target") ?? string.Empty).StartsWith("HoverVeil.Opacity", StringComparison.Ordinal))
                .Select(setter => (string?)setter.Attribute("Value") ?? string.Empty)
                .ShouldHaveSingleItem($"{key}'s PointerOver does not show HoverVeil at a strength.")
                .ShouldMatch(@"^\{StaticResource \w*VeilOpacity\}$");

            foreach (var state in new[] { "PointerOver", "Pressed" })
            {
                template.Descendants()
                    .Single(element => element.Name.LocalName == "VisualState"
                        && (string?)element.Attribute(XName.Get("Name", X)) == state)
                    .Descendants()
                    .Where(setter => setter.Name.LocalName == "Setter")
                    .Select(setter => (string?)setter.Attribute("Target"))
                    .ShouldBe(["HoverVeil.Visibility", "HoverVeil.Opacity"], $"{key}'s {state} does not show the veil.");
            }

            template.Descendants()
                .Where(element => element.Name.LocalName is "Storyboard" or "VisualTransition")
                .ShouldBeEmpty($"{key} fades. A press answers at once, and nothing fades under a pointer.");
        }

        var states = Olivo()
            .Descendants()
            .Where(element => element.Name.LocalName == "VisualState"
                && (string?)element.Attribute(XName.Get("Name", X)) == "PointerOver")
            .ToArray();

        states.ShouldNotBeEmpty("The dictionary names no PointerOver state, so this checks nothing.");

        string[] answers = ["OlivoButtonTemplate", "PrincipalActTemplate"];

        var elsewhere = states
            .Where(state => state.Descendants().Any(child => child.Name.LocalName is "Setter" or "Storyboard"))
            .Where(state => state.Ancestors()
                .All(ancestor => !answers.Contains((string?)ancestor.Attribute(XName.Get("Key", X)) ?? string.Empty)))
            .Select(state => At(state).TrimEnd(' ', ':'))
            .ToArray();

        elsewhere.ShouldBeEmpty(
            "These PointerOver states draw something outside the presses that answer a cursor: "
            + string.Join("; ", elsewhere));
    }

    [Fact]
    public void The_platform_accent_is_olivo_in_both_themes()
    {
        foreach (var theme in Themes)
        {
            var olive = Brushes(theme)["OliveBrush"];
            var colours = ThemeDictionary(theme)
                .Elements()
                .Where(element => element.Name.LocalName == "Color")
                .ToDictionary(
                    colour => (string?)colour.Attribute(XName.Get("Key", X)) ?? string.Empty,
                    colour => colour.Value,
                    StringComparer.Ordinal);

            foreach (var key in PlatformAccent)
            {
                colours.ShouldContainKey(key, $"{theme} does not override {key}.");
                colours[key].ShouldBe(
                    olive,
                    $"{key} in {theme} is not OliveBrush's value, so the platform draws something in "
                    + "Windows' accent.");
            }
        }
    }

    [Theory]
    [InlineData("OlivoButtonBase")]
    [InlineData("TheRowItself")]
    [InlineData("Option")]
    [InlineData("Tick")]
    public void Every_pressable_style_shows_the_hand(string key)
    {
        var shows = SettersOf(StyleNamed(key))
            .Any(setter => (string?)setter.Attribute("Property") == "local:HandCursor.IsShown"
                && (string?)setter.Attribute("Value") == "True");

        shows.ShouldBeTrue($"{key} sets no local:HandCursor.IsShown, so what it draws shows the arrow.");
    }

    [Theory]
    [InlineData("TypedField")]
    [InlineData("TypedSecret")]
    public void A_field_and_its_text_stand_centred_at_the_control_height(string key)
    {
        var template = StyleNamed(key)
            .Descendants()
            .Where(element => element.Name.LocalName == "ControlTemplate")
            .Single();

        string? Part(string name) => template
            .Descendants()
            .Where(element => (string?)element.Attribute(XName.Get("Name", X)) == name)
            .Select(element => (string?)element.Attribute("VerticalAlignment"))
            .Single();

        Part("ContentElement").ShouldBe("Center", $"{key}'s text is not centred.");
        Part("PlaceholderTextContentPresenter").ShouldBe("Center", $"{key}'s hint is not centred.");

        template
            .Descendants()
            .Single(element => (string?)element.Attribute(XName.Get("Name", X)) == "BorderElement")
            .Attribute("Height")?.Value
            .ShouldBe("{StaticResource ControlHeight}", $"{key}'s box does not stand at the control height.");
    }

    [Fact]
    public void The_notice_puts_its_act_on_the_right()
    {
        var notice = StyleNamed("Notice");

        int ColumnOf(string button) => notice
            .Descendants()
            .Where(element => element.Name.LocalName == "Button"
                && (string?)element.Attribute(XName.Get("Name", X)) == button)
            .Select(element => int.Parse(
                (string?)element.Attribute("Grid.Column") ?? "0",
                System.Globalization.CultureInfo.InvariantCulture))
            .Single();

        ColumnOf("PrimaryButton").ShouldBeGreaterThan(
            ColumnOf("CloseButton"),
            "The primary press is not in a later column than the close press, so the act is on the left.");
    }

    private static bool IsTheDictionary(FileInfo file) =>
        file.Name.Equals("Olivo.xaml", StringComparison.Ordinal);

    private static XDocument Olivo() => XDocument.Load(
        AppSources.With(".xaml").Single(IsTheDictionary).FullName, LoadOptions.SetLineInfo);

    private static string At(XElement element) =>
        ((IXmlLineInfo)element).HasLineInfo() ? $"line {((IXmlLineInfo)element).LineNumber}: " : string.Empty;

    private static string Project() => File.ReadAllText(
        AppSources.At(Path.Combine("MeetingTranscriber.App", "MeetingTranscriber.App.csproj")).FullName);

    private const string X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly IReadOnlySet<string> Reads = new HashSet<string>
    {
        "AutomationProperties.AcceleratorKey",
        "AutomationProperties.AccessKey",
        "AutomationProperties.FullDescription",
        "AutomationProperties.HelpText",
        "AutomationProperties.ItemStatus",
        "AutomationProperties.ItemType",
        "AutomationProperties.LocalizedControlType",
        "AutomationProperties.LocalizedLandmarkType",
        "AutomationProperties.Name",
        "CloseButtonText",
        "Content",
        "Description",
        "Header",
        "PlaceholderText",
        "PrimaryButtonText",
        "SecondaryButtonText",
        "Text",
        "Title",
        "ToolTipService.ToolTip",
    };

    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [GeneratedRegex(@"\{(?:Static|Theme)Resource\s+(?<key>[A-Za-z0-9_]+)\s*\}")]
    private static partial Regex Named();

    [GeneratedRegex(
        @"^\|[^|]+\|\s*`(?<value>#[0-9A-Fa-f]{6})`\s*\|\s*`(?<dark>#[0-9A-Fa-f]{6})`\s*\|[^|]+\|\s*`(?<key>\w+Brush)`\s*\|",
        RegexOptions.Multiline)]
    private static partial Regex PaletteRow();

    [GeneratedRegex(@"(?<![0-9A-Fa-f])#[0-9A-Fa-f]{3,8}(?![0-9A-Fa-f])")]
    private static partial Regex Hex();

    [GeneratedRegex(@"^\|\s*`(?<value>#[0-9A-Fa-f]{3,8})`\s*\|[^|]+\|\s*$")]
    private static partial Regex WaitingRow();

    [GeneratedRegex(@"EaseInOut|BounceEase|ElasticEase|BackEase")]
    private static partial Regex EasesBothWays();

    [GeneratedRegex(
        @"FontSize\s*=\s*\d"
        + @"|new\s+SolidColorBrush\b"
        + @"|Color(?:s|Helper)?\.From[A-Za-z]*\s*\("
        + @"|Colors\.[A-Za-z]"
        + @"|new\s+Setter\s*\(\s*[\w.]*(?:" + CarriesAValueSpelt + @")Property\s*,(?>\s*)" + ThroughOlivo
        + @"|new\s+Setter\s*\{[^}]*(?:" + CarriesAValueSpelt + @")Property[^}]*Value\s*=(?>\s*)" + ThroughOlivo)]
    private static partial Regex ValueInCode();

    private const string ThroughOlivo = @"(?![A-Za-z_@(])";

    [GeneratedRegex(@"\{StaticResource\s+(?<key>[A-Za-z0-9_]+)\s*\}")]
    private static partial Regex StaticallyNamed();

    [GeneratedRegex(
        @"\bPainted\s*\(|\((?:Solid)?Brush\)\s*[\w.]*Resources\[|Resources\[[^\]]*\]\s*as\s+(?:Solid)?Brush")]
    private static partial Regex BrushLookedUp();

    [GeneratedRegex(@"(?:Resources\[|Chrome\(|Sized\()""(?<key>\w+)""")]
    private static partial Regex KeyInCode();

    [GeneratedRegex(@"x:Key=""\w+""")]
    private static partial Regex Defines();
}
