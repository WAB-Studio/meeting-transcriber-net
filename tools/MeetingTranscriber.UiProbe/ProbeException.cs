namespace MeetingTranscriber.UiProbe;

// A finding about the screen or the application (exit 1), as opposed to the probe itself breaking
// (exit 3). Not sealed so every finding derives from it and no host has to remember to re-raise.
public class ProbeException(string message) : Exception(message);

// A `see` whose window would not be photographed, carrying the tree it did read. Still a failure:
// both hosts hand the tree back and mark the answer as one.
internal sealed class ScreenshotException(string tree, string message) : ProbeException(message)
{
    internal string Tree { get; } = tree;
}
