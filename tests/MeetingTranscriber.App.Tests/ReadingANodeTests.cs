using System.Text.RegularExpressions;

namespace MeetingTranscriber.App.Tests;

public class ReadingANodeTests
{
    private static readonly string Screen =
        Path.Combine("MeetingTranscriber.App", "ReadingANode.xaml.cs");

    private static readonly string Markup =
        Path.Combine("MeetingTranscriber.App", "ReadingANode.xaml");

    [Fact]
    public void Every_section_a_statement_can_be_in_has_a_bullet_on_this_screen() =>
        EnumTable.Read(
                Screen,
                "kind",
                "InsightKind",
                Path.Combine("MeetingTranscriber.Domain", "Knowledge", "MeetingInsights.cs"))
            .ShouldNameItsWholeEnum("InsightKind");

    [Fact]
    public void Every_style_this_screen_names_is_one_it_declares()
    {
        var named = Regex.Matches(
                File.ReadAllText(AppSources.At(Screen).FullName),
                @"Chrome\(""(?<key>\w+)""\)")
            .Select(match => match.Groups["key"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var declared = Regex.Matches(
                File.ReadAllText(AppSources.At(Markup).FullName),
                @"x:Key=""(?<key>\w+)""")
            .Select(match => match.Groups["key"].Value)
            .ToArray();

        named.ShouldNotBeEmpty("ReadingANode.xaml.cs names no style, so this check reads nothing.");
        declared.ShouldNotBeEmpty("ReadingANode.xaml declares no style, so this check reads nothing.");

        named.Except(declared, StringComparer.Ordinal).ShouldBeEmpty(
            "ReadingANode.xaml declares no style by these names, so the screen throws where it is "
            + "drawn.");
    }

    [Fact]
    public void The_empty_arm_of_the_node_screen_chooses_its_line_off_whether_there_is_more()
    {
        var source = File.ReadAllText(AppSources.At(Screen).FullName);

        var arm = Regex.Match(
            source,
            @"if \(meetings\.Count == 0\)\s*\{(?<body>.*?)\n {8}\}",
            RegexOptions.Singleline);

        arm.Success.ShouldBeTrue("The empty arm of Render moved or was renamed.");

        arm.Groups["body"].Value.ShouldContain("Node_NothingHasBeenSaidAboutThisYet");
        arm.Groups["body"].Value.ShouldContain("Node_ThereIsMoreThanThisScreenShows");
    }
}
