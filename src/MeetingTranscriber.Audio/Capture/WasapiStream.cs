using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;

using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MeetingTranscriber.Audio.Capture;

// One WASAPI capture stream with its own polling loop. NAudio's WasapiCapture discards the device
// position and the QPC instant GetBuffer reports for each block, and those two are what places
// audio on the timeline; AudioClient and AudioCaptureClient are public, so the loop lives here.
internal sealed class WasapiStream : IDisposable
{
    private const int BufferedMs = 100;

    private const long TicksPerMillisecond = 10_000;

    private readonly AudioChannel channel;
    private readonly AudioClient client;
    private readonly IDisposable? endpoint;
    private readonly byte[] block;
    private readonly int bytesPerFrame;
    private readonly int pollMs;
    private Action<CapturePacket>? captured;
    private Action<Exception?>? finished;

    // Written on the loop thread; read by the caller even when the loop missed its deadline.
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
        Positions = positions;
        WaveFormat = format;
        bytesPerFrame = format.Channels * format.BitsPerSample / 8;
        block = new byte[client.BufferSize * bytesPerFrame];

        // Half of what the device buffers, so a late poll still finds room before the ring wraps.
        pollMs = Math.Max(1, client.BufferSize * 1000 / format.SampleRate / 2);
    }

    internal WaveFormat WaveFormat { get; }

    // Set for a loopback, whose virtual device numbers no frames: its packets are placed by the
    // clock, and the sequence is handed to the stream that replaces this one on a move.
    internal FramePositions? Positions { get; }

    internal bool Abandoned => loop is { Abandoned: true };

    // Asked by whoever keeps the packet, not the loop: during a move two streams hand blocks over
    // for a moment, and only the current one's may advance the channel's sequence.
    internal CapturePacket Place(CapturePacket packet) =>
        Positions is null
            ? packet
            : packet with
            {
                DevicePosition = Positions.For(
                    packet.CapturedAt, packet.TimingIsSound, packet.Samples.Length / bytesPerFrame),
            };

    // Opening the endpoint, its client, its mix format and Initialize are all synchronous driver
    // calls, so they share one deadline; whatever was obtained is let go of if a later step refuses.
    internal static WasapiStream OpenMicrophone(AudioDevice device)
    {
        var named = $"{AudioChannel.Microphone} device";
        return TimedCall.Answering(
            named,
            () =>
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
                    DeviceRelease.DisposeQuietly(client);
                    DeviceRelease.DisposeQuietly(endpoint);
                    throw;
                }

                return Initialize(AudioChannel.Microphone, client, mixing, AudioClientStreamFlags.None, endpoint, positions: null);
            },
            () => AudioDeviceWedgedException.NoAnswerFrom(named));
    }

    internal static WasapiStream OpenProcessLoopback(AudioProcess process, FramePositions? positions) =>
        OpenLoopback("program", () => ProcessLoopback.Activate(process), positions);

    internal static WasapiStream OpenSystemLoopback(FramePositions? positions) =>
        OpenLoopback("machine", ProcessLoopback.ActivateExcludingSelf, positions);

    // The virtual loopback client will not say what it mixes at, so the default render endpoint's
    // mix format is asked for and WASAPI converts into it.
    private static WasapiStream OpenLoopback(
        string named, Func<AudioClient> activate, FramePositions? positions)
    {
        const AudioClientStreamFlags converting =
            AudioClientStreamFlags.Loopback
            | AudioClientStreamFlags.AutoConvertPcm
            | AudioClientStreamFlags.SrcDefaultQuality;

        var device = $"{AudioChannel.Loopback} {named}";
        return TimedCall.Answering(
            device,
            () =>
            {
                var format = AudioDevices.EngineFormat();

                return Initialize(
                    AudioChannel.Loopback,
                    activate(),
                    format,
                    converting,
                    endpoint: null,
                    positions ?? new FramePositions(format.SampleRate));
            },
            () => AudioDeviceWedgedException.NoAnswerFrom(device));
    }

    private static WasapiStream Initialize(
        AudioChannel channel,
        AudioClient client,
        WaveFormat format,
        AudioClientStreamFlags how,
        IDisposable? endpoint,
        FramePositions? positions)
    {
        try
        {
            client.Initialize(AudioClientShareMode.Shared, how, BufferedMs * TicksPerMillisecond, 0, format, Guid.Empty);

            return new WasapiStream(channel, client, format, endpoint, positions);
        }
        catch
        {
            DeviceRelease.DisposeQuietly(client);
            DeviceRelease.DisposeQuietly(endpoint);
            throw;
        }
    }

    internal void Start(Action<CapturePacket> onPacket, Action<Exception?> onEnd)
    {
        captured = onPacket;
        finished = onEnd;

        loop = CaptureLoop.Start($"{channel} capture", Run);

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

    // Releasing a client is a driver call too, so it runs on its own bounded thread. A stream whose
    // loop was abandoned keeps everything: a thread nothing can stop is still inside it.
    public void Dispose()
    {
        loop?.Dispose();

        if (Abandoned)
        {
            return;
        }

        release ??= DeviceRelease.Start($"{channel} release", () =>
        {
            DeviceRelease.DisposeQuietly(client);
            DeviceRelease.DisposeQuietly(endpoint);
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

    // The packet's samples point into one reused buffer: every consumer copies them before the
    // next block is drained.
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
                captured?.Invoke(new CapturePacket(
                    channel,
                    position,
                    MonotonicInstant.FromTicks(instant),
                    block.AsMemory(0, length),
                    !flags.HasFlag(AudioClientBufferFlags.TimestampError)));
            }
        }
    }
}
