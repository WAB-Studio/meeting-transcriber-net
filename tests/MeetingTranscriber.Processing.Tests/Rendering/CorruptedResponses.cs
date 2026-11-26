using System.Text.RegularExpressions;

namespace MeetingTranscriber.Processing.Tests.Rendering;

internal static class CorruptedResponses
{
    private static readonly Regex Reported = new(@"""confidence"":[0-9.]+,""channel"":");

    internal static string WithConfidenceOffTheScale(string response)
    {
        Reported.IsMatch(response).ShouldBeTrue(
            "the fixture no longer carries an utterance's confidence in the shape this edits, so "
            + "what it hands back is the response unchanged and every probe over it proves nothing");

        return Reported.Replace(response, @"""confidence"":1.5,""channel"":");
    }
}
