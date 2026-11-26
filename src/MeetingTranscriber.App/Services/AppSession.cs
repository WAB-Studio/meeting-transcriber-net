using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Presentation;

namespace MeetingTranscriber.App.Services;

public sealed class AppSession
{
    public UiLanguage Language { get; set; } = UiLanguages.WhenWindowsSpeaksNeither;

    public CorpusFolder? Corpus { get; set; }

    public bool IsRecording { get; set; }

    public string Text(UiText text, params object?[] values) => TextLine.Says(text, values).In(Language);
}
