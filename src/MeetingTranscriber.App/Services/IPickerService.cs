namespace MeetingTranscriber.App.Services;

public interface IPickerService
{
    Task<DirectoryInfo?> PickFolderAsync();

    Task<FileInfo?> PickFileAsync(params string[] types);
}
