using System.Globalization;

using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Cli.Deepgram;

// The consent every Deepgram spend at this prompt rests on: the minutes are shown and must be
// typed back, so a stray Enter or a misread line sends nothing.
public static class CostConfirmation
{
    public const string AccountNotice =
        "the spend lands on whatever Deepgram account this machine's key belongs to. Point that "
        + "key at a test project first if that is not what you want charged: "
        + "'meeting-transcriber key --set'.";

    // Rounded up, the direction that cannot understate a bill.
    public static int Minutes(Duration length) => (int)Math.Ceiling(length.Milliseconds / 60_000.0);

    public static bool Ask(int minutes, TextWriter output, Func<string?> typed)
    {
        Report.Line(
            output,
            "confirm",
            $"type {minutes} and press Enter to send {minutes} minute(s) of audio to Deepgram. "
            + "Anything else sends nothing.");

        return typed()?.Trim() == minutes.ToString(CultureInfo.InvariantCulture);
    }
}
