namespace MeetingTranscriber.App.Messages;

public sealed record MeetingsMoved(DirectoryInfo From, DirectoryInfo To, bool RemoveTheOld);
