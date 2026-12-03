namespace MeetingTranscriber.App.ViewModels;

// A row whose name is edited where it stands: Settings › Labels names projects and types the same way.
public interface INamedInPlace
{
    bool IsSaved { get; }

    bool IsEditing { get; }

    void Rename();

    Task SaveAsync();

    void Cancel();
}
