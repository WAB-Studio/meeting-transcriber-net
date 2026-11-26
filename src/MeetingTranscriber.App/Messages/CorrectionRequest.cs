namespace MeetingTranscriber.App.Messages;

public sealed record CorrectionRequest(Guid Meeting, string? AsWritten);
