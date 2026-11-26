using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MeetingTranscriber.Audio.Devices;

public sealed class DeviceChanges : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator;

    private volatile bool _closed;

    private DeviceChanges(MMDeviceEnumerator enumerator) => _enumerator = enumerator;

    public event EventHandler? Changed;

    public static DeviceChanges Register() =>
        DeviceEnquiry.Answering(DeviceQuestion.DeviceChanges, () =>
        {
            var enumerator = new MMDeviceEnumerator();
            var listening = new DeviceChanges(enumerator);

            try
            {
                Refused(enumerator.RegisterEndpointNotificationCallback(listening));
            }
            catch
            {
                enumerator.Dispose();
                throw;
            }

            return listening;
        });

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;

        var enumerator = _enumerator;
        var listening = this;

        new Thread(() =>
        {
            try
            {
                enumerator.UnregisterEndpointNotificationCallback(listening);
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

    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
    }

    private static void Refused(int hresult)
    {
        if (hresult >= 0)
        {
            return;
        }

        var said = Marshal.GetExceptionForHR(hresult);

        throw new AudioCaptureException(
            $"Windows would not say when this machine's devices change: {said?.Message ?? $"0x{hresult:X8}"}",
            said ?? new COMException(null, hresult));
    }

    private void Say()
    {
        if (!_closed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
