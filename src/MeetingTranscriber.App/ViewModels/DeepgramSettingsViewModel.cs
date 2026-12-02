using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.App.ViewModels;

public sealed partial class DeepgramSettingsViewModel(IDeepgramKey deepgramKey, INotificationService notifications) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepKeyCommand))]
    public partial string Key { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? KeyState { get; private set; }

    [ObservableProperty]
    public partial bool KeyMayBeRemoved { get; private set; }

    public void Open() => Show();

    public void Close() => Key = string.Empty;

    [RelayCommand(CanExecute = nameof(CanKeepKey))]
    private void KeepKey()
    {
        try
        {
            deepgramKey.Keep(Key);
        }
        catch (DeepgramKeyException refused)
        {
            notifications.Error(refused.Refusal == DeepgramKeyRefusal.NothingInIt
                ? "Settings_ThatIsNotADeepgramKey".GetLocalized()
                : "Settings_ThisMachineWouldNotKeepTheKey".GetLocalized());
        }
        finally
        {
            Key = string.Empty;
        }

        Show();
    }

    private bool CanKeepKey() => Key.Length > 0;

    [RelayCommand]
    private void RemoveKey()
    {
        try
        {
            deepgramKey.Forget();
        }
        catch (DeepgramKeyException)
        {
        }

        if (Show() is not false)
        {
            notifications.Error("Settings_TheDeepgramKeyWasNotRemoved".GetLocalized());
        }
    }

    // Whether a key is kept, as far as Windows will say.
    private bool? Show()
    {
        bool? kept;

        try
        {
            kept = deepgramKey.IsThere;
        }
        catch (DeepgramKeyException)
        {
            kept = null;
        }

        KeyState = kept switch
        {
            true => "Settings_ADeepgramKeyIsKept".GetLocalized(),
            false => "Settings_NoDeepgramKeyIsKept".GetLocalized(),
            null => "Settings_WhetherADeepgramKeyIsKeptIsUnknown".GetLocalized(),
        };
        KeyMayBeRemoved = kept is not false;
        return kept;
    }
}
