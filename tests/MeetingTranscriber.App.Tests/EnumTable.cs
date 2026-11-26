using System.Text.RegularExpressions;

namespace MeetingTranscriber.App.Tests;

internal sealed partial class EnumTable
{
    private EnumTable(
        string screen,
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<string> declared,
        string? fallthrough)
    {
        Screen = screen;
        Answers = answers;
        Declared = declared;
        Fallthrough = fallthrough;
    }

    public string Screen { get; }

    public IReadOnlyDictionary<string, string> Answers { get; }

    public IReadOnlyList<string> Named => [.. Answers.Keys];

    public IReadOnlyList<string> Declared { get; }

    public string? Fallthrough { get; }

    public void ShouldNameItsWholeEnum(string over)
    {
        Declared.ShouldNotBeEmpty(
            $"nothing was found declaring {over}, so this check is reading nothing.");
        Named.ShouldNotBeEmpty(
            $"{Screen} was found holding no table over {over}, so this check is reading nothing.");

        Declared.Except(Named).ShouldBeEmpty(
            $"{Screen} has no answer for these members of {over}, so one of them is shown to "
            + "somebody as another or as nothing at all.");

        Named.Except(Declared).ShouldBeEmpty(
            $"{Screen} answers for members {over} does not have, so an arm left behind by a rename "
            + "is reading as a table that is complete.");

        Fallthrough.ShouldBe(
            "throw",
            customMessage: $"{Screen}'s table over {over} answers an unknown member with something "
            + "rather than throwing, so a member added later is shown to somebody as a different "
            + "one.");
    }

    public static EnumTable Read(string screen, string over, string enumeration, string declaredIn)
    {
        var source = File.ReadAllText(Source(screen));
        var name = Path.GetFileName(screen);

        var tables = Regex.Matches(
            source,
            $@"{Regex.Escape(over)} switch\r?\n\s*\{{.*?\r?\n[ ]*\}};",
            RegexOptions.Singleline);

        tables.Count.ShouldBeGreaterThan(
            0,
            $"{name} no longer holds a `{over} switch`, so this test is reading nothing. Whatever "
            + "replaced it needs holding to the same rule.");

        var read = tables
            .Select(table => (Table: table, Answers: Arms(table.Value, enumeration)))
            .ToArray();

        var found = read.FirstOrDefault(table => table.Answers.Count > 0, read[^1]);
        var fallthrough = Fallthroughs().Match(found.Table.Value);

        return new EnumTable(
            name,
            found.Answers,
            Members(enumeration, declaredIn),
            fallthrough.Success ? fallthrough.Groups["answer"].Value : null);
    }

    private static Dictionary<string, string> Arms(string table, string enumeration) => Regex
        .Matches(table, $@"^[ ]*{Regex.Escape(enumeration)}\.(?<name>\w+)\s*=>(?<answer>[^\r\n]*)", RegexOptions.Multiline)
        .DistinctBy(arm => arm.Groups["name"].Value, StringComparer.Ordinal)
        .ToDictionary(
            arm => arm.Groups["name"].Value,
            arm => arm.Groups["answer"].Value.Trim(),
            StringComparer.Ordinal);

    private static IReadOnlyList<string> Members(string enumeration, string declaredIn)
    {
        var declared = File.ReadAllText(Source(declaredIn));

        var body = Regex.Match(declared, $@"enum {Regex.Escape(enumeration)}\r?\n\{{(?<body>.*?)\r?\n\}}", RegexOptions.Singleline);

        body.Success.ShouldBeTrue($"{Path.GetFileName(declaredIn)} no longer declares `enum {enumeration}`.");

        return [.. Member().Matches(body.Groups["body"].Value).Select(match => match.Groups["name"].Value)];
    }

    private static string Source(string relative) => AppSources.At(relative).FullName;

    [GeneratedRegex(@"^[ ]*_\s*=>\s*(?<answer>\w+)", RegexOptions.Multiline)]
    private static partial Regex Fallthroughs();

    [GeneratedRegex(@"^[ ]{4}(?<name>\w+)[ ]*(?:=[^,\r\n]*)?,?[ ]*\r?$", RegexOptions.Multiline)]
    private static partial Regex Member();
}
