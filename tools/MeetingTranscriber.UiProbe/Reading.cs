using System.Windows.Automation;

namespace MeetingTranscriber.UiProbe;

// One property off an element that may have gone since it was found (a card rebuilt, a popup
// dismissed): a blank instead of a tree that stops half way.
internal static class Reading
{
    internal static T? Of<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    // Three-valued: an element that went away is neither enabled nor disabled.
    internal static bool? Flag(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }
}
