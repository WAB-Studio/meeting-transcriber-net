using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;

namespace MeetingTranscriber.App.Services;

public sealed class PickerService
{
    public async Task<DirectoryInfo?> PickFolderAsync(WindowId window) =>
        await new FolderPicker(window).PickSingleFolderAsync() is { } picked ? new DirectoryInfo(picked.Path) : null;

    public async Task<FileInfo?> PickFileAsync(WindowId window, params string[] types)
    {
        var picker = new FileOpenPicker(window);
        foreach (var type in types)
        {
            picker.FileTypeFilter.Add(type);
        }

        return await picker.PickSingleFileAsync() is { } picked ? new FileInfo(picked.Path) : null;
    }
}
