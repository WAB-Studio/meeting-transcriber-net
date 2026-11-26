using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

using MeetingTranscriber.Domain.Audio;

using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MeetingTranscriber.Audio;

internal sealed class WasapiStream : IDisposable
{
    private const int BufferedMs = 100;

    private const long TicksPerMillisecond = 10_000;

    private readonly AudioChannel channel;
    private readonly AudioClient client;

    private readonly IDisposable? endpoint;

    private readonly FramePositions? positions;
    private readonly byte[] block;
    private readonly int bytesPerFrame;
    private readonly int pollMs;
    private Action<CapturePacket>? captured;
    private Action<Exception?>? finished;

    private volatile Exception? refused;

    private CaptureLoop? loop;
    private DeviceRelease? release;

    private WasapiStream(
        AudioChannel channel,
        AudioClient client,
        WaveFormat format,
        IDisposable? endpoint,
        FramePositions? positions)
    {
        this.channel = channel;
        this.client = client;
        this.endpoint = endpoint;
        this.positions = positions;
        WaveFormat = format;
        bytesPerFrame = format.Channels * format.BitsPerSample / 8;
        block = new byte[client.BufferSize * bytesPerFrame];

        pollMs = Math.Max(1, client.BufferSize * 1000 / format.SampleRate / 2);
    }

    internal WaveFormat WaveFormat { get; }

    internal FramePositions? Positions => positions;

    internal CapturePacket Place(CapturePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        return positions is null
            ? packet
            : packet with
            {
                DevicePosition = positions.For(
                    packet.CapturedAt, packet.TimingIsSound, packet.Samples.Length / bytesPerFrame),
            };
    }

    internal bool Abandoned => loop is { Abandoned: true };

    internal static WasapiStream On(AudioDevice device, AudioChannel channel)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (channel is not AudioChannel.Microphone)
        {
            throw new AudioContractException(
                $"An endpoint is a microphone, so there is no capturing one onto '{channel}'.");
        }

        return DeviceOpen.Answering($"{channel} device", () =>
        {
            var endpoint = AudioDevices.Open(device);
            AudioClient? client = null;
            WaveFormat mixing;

            try
            {
                client = endpoint.AudioClient;
                mixing = client.MixFormat;
            }
            catch
            {
                DeviceRelease.LetGoOf(client);
                DeviceRelease.LetGoOf(endpoint);
                throw;
            }

            return Ready(
                channel, client!, mixing, AudioClientStreamFlags.None, endpoint, positions: null);
        });
    }

    internal static WasapiStream Following(AudioProcess process, FramePositions? placedBy = null)
    {
        ArgumentNullException.ThrowIfNull(process);

        return Loopback("program", () => ProcessLoopback.Following(process), placedBy);
    }

    internal static WasapiStream TheWholeMachine(FramePositions? placedBy = null) =>
        Loopback("machine", ProcessLoopback.EverythingThisMachinePlays, placedBy);

    private static WasapiStream Loopback(
        string named, Func<AudioClient> activate, FramePositions? placedBy)
    {
        const AudioClientStreamFlags converting =
            AudioClientStreamFlags.Loopback
            | AudioClientStreamFlags.AutoConvertPcm
            | AudioClientStreamFlags.SrcDefaultQuality;

        return DeviceOpen.Answering($"{AudioChannel.Loopback} {named}", () =>
        {
            var format = AudioDevices.EngineFormat();

            return Ready(
                AudioChannel.Loopback,
                activate(),
                format,
                converting,
                endpoint: null,
                placedBy ?? new FramePositions(format.SampleRate));
        });
    }

    private static WasapiStream Ready(
        AudioChannel channel,
        AudioClient client,
        WaveFormat format,
        AudioClientStreamFlags how,
        IDisposable? endpoint,
        FramePositions? positions)
    {
        try
        {
            client.Initialize(
                AudioClientShareMode.Shared,
                how,
                BufferedMs * TicksPerMillisecond,
                0,
                format,
                Guid.Empty);

            return new WasapiStream(channel, client, format, endpoint, positions);
        }
        catch
        {
            DeviceRelease.LetGoOf(client);
            DeviceRelease.LetGoOf(endpoint);

            throw;
        }
    }

    internal void Start(Action<CapturePacket> onPacket, Action<Exception?> onEnd)
    {
        ArgumentNullException.ThrowIfNull(onPacket);
        ArgumentNullException.ThrowIfNull(onEnd);

        captured = onPacket;
        finished = onEnd;

        loop = CaptureLoop.Draining($"{channel} capture", Run);

        if (refused is not null)
        {
            loop.Dispose();

            if (!loop.Abandoned)
            {
                loop = null;
            }

            ExceptionDispatchInfo.Capture(refused).Throw();
        }

        if (loop.Abandoned)
        {
            throw AudioDeviceWedgedException.NoAnswerFrom($"{channel} device");
        }
    }

    internal void Stop() => loop?.AskToStop();

    internal bool Stopped()
    {
        loop?.Dispose();
        return !Abandoned;
    }

    public void Dispose()
    {
        loop?.Dispose();

        if (Abandoned)
        {
            return;
        }

        release ??= DeviceRelease.Of($"{channel} release", () =>
        {
            DeviceRelease.LetGoOf(client);
            DeviceRelease.LetGoOf(endpoint);
        });

        release.Dispose();
    }

    private void Run(CaptureLoop loop)
    {
        AudioCaptureClient capture;
        try
        {
            capture = client.AudioCaptureClient;
            client.Start();
        }
        catch (Exception no)
        {
            refused = no;
            loop.Underway();

            if (loop.Abandoned)
            {
                finished?.Invoke(no);
            }

            return;
        }

        loop.Underway();

        Exception? failure = null;
        try
        {
            try
            {
                while (loop.Running)
                {
                    Thread.Sleep(pollMs);
                    Drain(capture);
                }

                Drain(capture);
            }
            finally
            {
                client.Stop();
            }
        }
        catch (Exception broke)
        {
            failure = broke;
        }
        finally
        {
            loop.AskToStop();
            finished?.Invoke(failure);
        }
    }

    private void Drain(AudioCaptureClient capture)
    {
        while (capture.GetNextPacketSize() > 0)
        {
            var buffer = capture.GetBuffer(out var frames, out var flags, out var position, out var instant);
            var length = frames * bytesPerFrame;

            try
            {
                if (frames <= 0)
                {
                    continue;
                }

                if (flags.HasFlag(AudioClientBufferFlags.Silent))
                {
                    Array.Clear(block, 0, length);
                }
                else
                {
                    Marshal.Copy(buffer, block, 0, length);
                }
            }
            finally
            {
                capture.ReleaseBuffer(frames);
            }

            if (frames > 0)
            {
                var at = MonotonicInstant.FromTicks(instant);

                captured?.Invoke(new CapturePacket(
                    channel,
                    position,
                    at,
                    block.AsMemory(0, length),
                    !flags.HasFlag(AudioClientBufferFlags.TimestampError)));
            }
        }
    }
}
