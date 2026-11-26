using System.Runtime.InteropServices;

using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MeetingTranscriber.Audio.Devices;

public static class AudioDevices
{
    public static IReadOnlyList<AudioDevice> Microphones() =>
        DeviceEnquiry.Answering(DeviceQuestion.Microphones, () => Endpoints(DataFlow.Capture));

    public static AudioDevice DefaultPlayback() =>
        DeviceEnquiry.Answering(DeviceQuestion.PlaybackDevice, DefaultRenderDevice);

    private static AudioDevice DefaultRenderDevice() => Ask(() =>
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Console))
        {
            throw new AudioCaptureException(
                "Windows names no playback device, so there is nothing for channel 0 to listen to.");
        }

        using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        return Described(endpoint, isDefault: true);
    });

    public static AudioDevice Choose(IReadOnlyList<AudioDevice> devices, string? wanted)
    {
        ArgumentNullException.ThrowIfNull(devices);

        if (devices.Count == 0)
        {
            throw new AudioCaptureException("This machine has no active microphone.");
        }

        if (string.IsNullOrWhiteSpace(wanted))
        {
            return Only(devices.Where(device => device.IsDefault).ToArray(), devices);
        }

        var named = devices
            .Where(device =>
                device.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                || device.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (named.Length == 0)
        {
            named = devices
                .Where(device => device.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        }

        return named.Length switch
        {
            1 => named[0],
            0 => throw new AudioCaptureException(
                $"No microphone here is called '{wanted}'. There is {Names(devices)}."),
            _ => throw new AudioCaptureException(
                $"'{wanted}' names {named.Length} microphones: {Names(named)}. Say which by its id."),
        };
    }

    internal static WaveFormat EngineFormat() => Ask(() =>
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Console))
        {
            throw new AudioCaptureException(
                "Windows names no playback device, so nothing says what the machine is mixing at.");
        }

        using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        using var client = endpoint.AudioClient;
        return client.MixFormat;
    });

    internal static MMDevice Open(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        return Ask(() =>
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.GetDevice(device.Id);
        });
    }

    private static AudioDevice Only(AudioDevice[] standard, IReadOnlyList<AudioDevice> devices) =>
        standard.Length switch
        {
            1 => standard[0],
            0 => throw new AudioCaptureException(
                $"Windows names no default microphone. Name one of {Names(devices)}."),
            _ => throw new AudioCaptureException(
                $"{standard.Length} microphones call themselves the default: {Names(standard)}. Name one."),
        };

    private static IReadOnlyList<AudioDevice> Endpoints(DataFlow flow) => Ask<IReadOnlyList<AudioDevice>>(() =>
    {
        using var enumerator = new MMDeviceEnumerator();
        using MMDevice? standard = enumerator.HasDefaultAudioEndpoint(flow, Role.Console)
            ? enumerator.GetDefaultAudioEndpoint(flow, Role.Console)
            : null;
        var standardId = standard?.ID;

        return
        [
            .. enumerator
                .EnumerateAudioEndPoints(flow, DeviceState.Active)
                .Select(endpoint =>
                {
                    using (endpoint)
                    {
                        return Described(endpoint, endpoint.ID == standardId);
                    }
                }),
        ];
    });

    private static AudioDevice Described(MMDevice endpoint, bool isDefault) =>
        new(endpoint.ID, endpoint.FriendlyName, isDefault) { Kind = KindOf(endpoint) };

    private static EndpointKind KindOf(MMDevice endpoint)
    {
        try
        {
            var properties = endpoint.Properties;
            if (!properties.Contains(PropertyKeys.PKEY_AudioEndpoint_FormFactor))
            {
                return EndpointKind.Unsaid;
            }

            return properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value switch
            {
                uint declared => EndpointKinds.Of(unchecked((int)declared)),
                int declared => EndpointKinds.Of(declared),
                _ => EndpointKind.Unsaid,
            };
        }
        catch (Exception unreadable) when (unreadable is COMException or NotImplementedException or ArgumentException)
        {
            return EndpointKind.Unsaid;
        }
    }

    private static T Ask<T>(Func<T> question)
    {
        try
        {
            return question();
        }
        catch (COMException refused)
        {
            throw new AudioCaptureException(
                $"Windows would not answer about its audio devices: {refused.Message}", refused);
        }
    }

    private static string Names(IReadOnlyList<AudioDevice> devices) =>
        string.Join(", ", devices.Select(device => $"'{device.Name}'"));
}
