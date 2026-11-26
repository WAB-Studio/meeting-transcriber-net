namespace MeetingTranscriber.Recording;

// Recording into a corpus refused for a reason that is neither a device's nor the corpus's own:
// the two halves asked to be joined in a way that does not hold.
public sealed class RecordingException(string message, Exception? inner = null)
    : Exception(message, inner);
