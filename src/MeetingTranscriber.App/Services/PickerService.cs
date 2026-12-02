using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;

namespace MeetingTranscriber.App.Services;

public sealed class PickerService : IPickerService
{
    private static WindowId Window => App.MainWindow.AppWindow.Id;

    public async Task<DirectoryInfo?> PickFolderAsync() =>
        await new FolderPicker(Window).PickSingleFolderAsync() is { } picked ? new DirectoryInfo(picked.Path) : null;

    public async Task<FileInfo?> PickFileAsync(params string[] types)
    {
        var picker = new FileOpenPicker(Window);
        foreach (var type in types)
        {
            picker.FileTypeFilter.Add(type);
        }

        return await picker.PickSingleFileAsync() is { } picked ? new FileInfo(picked.Path) : null;
    }
}
