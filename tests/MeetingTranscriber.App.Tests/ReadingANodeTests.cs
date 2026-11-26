using System.Text.RegularExpressions;

namespace MeetingTranscriber.App.Tests;

/// <summary>
/// The screen a node's story is read from, held to the two things no rule of its own can reach:
/// that it has a bullet for every section a statement can be in, and that every style it names at
/// the moment it draws is one its own markup declares.
/// </summary>
/// <remarks>
/// The same two checks <see cref="ReadingAMeetingTests"/> holds its screen to, and for the same
/// reason — <see cref="EnumTable"/>'s own remarks say why a build agent has to read source for
/// both.
/// </remarks>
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
                "LeftKind",
                Path.Combine("MeetingTranscriber.Domain", "Knowledge", "WhatTheAiLeft.cs"))
            .ShouldNameItsWholeEnum("LeftKind");

    /// <summary>
    /// Every style this screen looks up by name is one it declares.
    /// </summary>
    /// <remarks>
    /// <c>Chrome</c> reads this screen's own dictionary and never Olivo's directly — a screen
    /// naming Olivo's own key by its own name would throw the moment it drew, which is why the
    /// path pills go through <c>LastNode</c>/<c>PathNode</c> rather than through <c>Pill</c>/
    /// <c>PillButton</c> by name.
    /// </remarks>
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

    /// <summary>
    /// A node whose first meeting alone fills the read comes back with no runs at all, and that is
    /// a read that was cut and not a node nobody has said anything about.
    /// </summary>
    /// <remarks>
    /// Read out of source, like the two checks above, because the difference is which catalogue
    /// entry a branch names and not something a fact over <c>WholeMeetings</c> alone could show —
    /// the wrong text is still a string, drawn by a screen no test here opens.
    /// </remarks>
    [Fact]
    public void The_empty_arm_of_the_node_screen_chooses_its_line_off_whether_there_is_more()
    {
        var source = File.ReadAllText(AppSources.At(Screen).FullName);

        var arm = Regex.Match(
            source,
            @"if \(meetings\.Count == 0\)\s*\{(?<body>.*?)\n {8}\}",
            RegexOptions.Singleline);

        arm.Success.ShouldBeTrue("The empty arm of Render moved or was renamed.");

        arm.Groups["body"].Value.ShouldContain(nameof(UiTexts.NothingHasBeenSaidAboutThisYet));
        arm.Groups["body"].Value.ShouldContain(nameof(UiTexts.ThereIsMoreThanThisScreenShows));
    }
}
