using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.App.Services;

public sealed class AppSession
{
    public CorpusFolder? Corpus { get; set; }

    public bool IsRecording { get; set; }
}
