namespace MeetingTranscriber.Mcp;

// Something the caller can act on, returned as a tool error rather than ending the session.
internal sealed class ToolRefusalException(string message) : Exception(message);
