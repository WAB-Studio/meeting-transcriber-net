using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MeetingTranscriber.Audio.Devices;

// Says only that the machine's endpoints changed, never what: one headset plugged in arrives as
// an add, a state change and a default move, and the picker reads the devices again either way.
// Raised on Windows' notification thread; marshalling it is the caller's.
public sealed class DeviceChanges : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator enumerator;

    private volatile bool closed;

    private DeviceChanges(MMDeviceEnumerator enumerator) => this.enumerator = enumerator;

    public event EventHandler? Changed;

    public static DeviceChanges Register() =>
        DeviceEnquiry.Answering(DeviceQuestion.DeviceChanges, () =>
        {
            var enumerator = new MMDeviceEnumerator();
            var listening = new DeviceChanges(enumerator);

            var hresult = enumerator.RegisterEndpointNotificationCallback(listening);
            if (hresult < 0)
            {
                enumerator.Dispose();
                var said = Marshal.GetExceptionForHR(hresult) ?? new COMException(null, hresult);
                throw new AudioCaptureException(
                    $"Windows would not say when this machine's devices change: {said.Message}", said);
            }

            return listening;
        });

    // Unregistering can block inside a stuck audio service, so it is left to a thread nobody waits on.
    public void Dispose()
    {
        if (closed)
        {
            return;
        }

        closed = true;

        new Thread(() =>
        {
            try
            {
                enumerator.UnregisterEndpointNotificationCallback(this);
                enumerator.Dispose();
            }
            catch (COMException)
            {
            }
        })
        {
            IsBackground = true,
            Name = "no longer being told when this machine's devices change",
        }.Start();
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Say();

    public void OnDeviceAdded(string pwstrDeviceId) => Say();

    public void OnDeviceRemoved(string deviceId) => Say();

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Say();

    // Volumes, icons and drivers writing their own property stores: nothing a picker shows.
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
    }

    private void Say()
    {
        if (!closed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
