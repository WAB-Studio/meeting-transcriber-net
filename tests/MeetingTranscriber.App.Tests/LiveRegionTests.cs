using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MeetingTranscriber.App.Tests;

public partial class LiveRegionTests
{
    private const string LiveSetting = "AutomationProperties.LiveSetting";

    private static readonly XName Named = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    public static TheoryData<string> Screens() =>
        [.. AppSources.With(".xaml").Select(file => file.FullName)];

    [Fact]
    public void There_are_live_regions_to_check()
    {
        var regions = AppSources.With(".xaml").SelectMany(file => LiveRegions(file.FullName));

        regions.ShouldNotBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void A_live_region_does_not_carry_its_words_where_nothing_will_change_them(string path)
    {
        var bound = LiveRegions(path)
            .SelectMany(region => region.DescendantsAndSelf())
            .Where(Carries)
            .Select(NameOf)
            .ToArray();

        bound.ShouldBeEmpty(
            $"{Path.GetFileName(path)} puts the words of a live region in the XAML, where they are "
            + "set once while it is collapsed and never change again, so nothing is announced when "
            + "it appears. They belong in the code that shows it: " + string.Join("; ", bound));
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void Every_live_region_is_told_its_words_by_the_code_that_shows_it(string path)
    {
        var regions = LiveRegions(path);
        if (regions.Count == 0)
        {
            return;
        }

        var unnamed = regions.Where(region => region.Attribute(Named) is null).Select(NameOf).ToArray();

        unnamed.ShouldBeEmpty(
            $"{Path.GetFileName(path)} has live regions with no x:Name, so nothing can be shown to "
            + "set their words: " + string.Join("; ", unnamed));

        var behind = new FileInfo(path + ".cs");
        behind.Exists.ShouldBeTrue(
            $"{behind.Name} is where those words would be set, and there is no such file.");

        var code = File.ReadAllText(behind.FullName);
        var silent = regions
            .Select(region => region.Attribute(Named)!.Value)
            .Where(name => !Regex.IsMatch(code, $@"\bTell\(\s*{Regex.Escape(name)}\s*,"))
            .ToArray();

        silent.ShouldBeEmpty(
            $"{behind.Name} never tells these live regions anything, so they render blank and "
            + "announce nothing: " + string.Join("; ", silent));
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void No_live_region_lives_inside_something_the_screen_travels_off_it(string path)
    {
        var behind = new FileInfo(path + ".cs");
        if (!behind.Exists)
        {
            return;
        }

        var travelling = Travels()
            .Matches(File.ReadAllText(behind.FullName))
            .Select(match => match.Groups["element"].Value)
            .ToHashSet(StringComparer.Ordinal);

        if (travelling.Count == 0)
        {
            return;
        }

        var hidden = XDocument
            .Load(path)
            .Descendants()
            .Where(element => travelling.Contains(element.Attribute(Named)?.Value ?? string.Empty))
            .SelectMany(element => element.DescendantsAndSelf())
            .Where(IsALiveRegion)
            .Select(NameOf)
            .ToArray();

        hidden.ShouldBeEmpty(
            $"{Path.GetFileName(path)} puts live regions inside something {behind.Name} travels "
            + "off the screen, so they announce nothing for as long as it is away — which is the "
            + "whole of what a collapsed element costs a narrator: "
            + string.Join("; ", hidden));
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void No_live_region_lives_inside_something_that_starts_off_the_screen(string path)
    {
        var hidden = LiveRegions(path)
            .Where(region => region.Ancestors().Any(IsCollapsed))
            .Select(NameOf)
            .ToArray();

        hidden.ShouldBeEmpty(
            $"{Path.GetFileName(path)} puts live regions inside something the markup collapses, so "
            + "they are told their words while out of the automation tree and announce nothing on "
            + "the one frame they exist for. A line a narrator has to hear stands in a row that is "
            + "always there, and whatever appears beside it is its sibling: "
            + string.Join("; ", hidden));
    }

    [Fact]
    public void Something_on_these_screens_travels()
    {
        var named = AppSources
            .With(".xaml")
            .Select(file => new FileInfo(file.FullName + ".cs"))
            .Where(behind => behind.Exists)
            .SelectMany(behind => Travels().Matches(File.ReadAllText(behind.FullName)))
            .Select(match => match.Groups["element"].Value)
            .ToArray();

        named.ShouldNotBeEmpty(
            "no screen hands an element to ScreenMotion.ArriveOrLeave by name, so the check that "
            + "no live region is inside one has nothing to look at.");
    }

    [GeneratedRegex(@"ScreenMotion\.(?:ArriveOrLeave|Put|Fade)\(\s*(?<element>\w+)\s*,")]
    private static partial Regex Travels();

    private static bool IsCollapsed(XElement element) =>
        element.Attribute("Visibility")?.Value == "Collapsed";

    private static bool IsALiveRegion(XElement element) =>
        element.Attributes().Any(attribute => attribute.Name.LocalName == LiveSetting)
        || element.Elements().Any(child => child.Name.LocalName == LiveSetting);

    private static readonly string[] Words = ["Text", "Content", "Header", "AutomationProperties.Name"];

    private static bool Carries(XElement element) =>
        element.Attributes().Any(attribute => Words.Contains(attribute.Name.LocalName))
        || element.Elements().Any(child => Words.Any(word =>
            child.Name.LocalName == word
            || child.Name.LocalName.EndsWith("." + word, StringComparison.Ordinal)));

    private static IReadOnlyList<XElement> LiveRegions(string path) =>
        [.. XDocument.Load(path).Descendants().Where(IsALiveRegion)];

    private static string NameOf(XElement element) =>
        element.Attribute(Named)?.Value ?? element.Name.LocalName;
}
