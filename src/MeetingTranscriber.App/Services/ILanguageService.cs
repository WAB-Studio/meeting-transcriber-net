namespace MeetingTranscriber.App.Services;

public interface ILanguageService
{
    IReadOnlyList<string> Options { get; }

    int CurrentIndex { get; }

    void Choose(int index);
}
