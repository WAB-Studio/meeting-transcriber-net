using System.Globalization;

using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Cli;

// One label column for every command, so tests and pipes can read a value back by its label.
public static class Report
{
    private const int LabelWidth = 12;

    // Always at least one space, so a label as wide as the column stays separated from its value.
    public static void Line(TextWriter output, string label, string value) =>
        output.WriteLine($"{label.PadRight(LabelWidth - 1)} {value}");

    public static string Offset(Duration offset) =>
        offset.ToTimeSpan().ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture);

    public static string Megabytes(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d / 1024d:0.0} MB");
}
