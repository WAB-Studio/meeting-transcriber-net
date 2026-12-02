namespace MeetingTranscriber.App.Messages;

public sealed record CorpusChanged((DirectoryInfo From, DirectoryInfo To)? OldCopyToRemove = null);
