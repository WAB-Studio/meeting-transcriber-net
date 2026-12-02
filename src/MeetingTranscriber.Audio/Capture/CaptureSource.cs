using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Capture;

// One channel of a recording: the stream it listens to now, the spool every packet is written to
// as it arrives, and its meters. Packets are spooled exactly as the device numbered them; all
// alignment and resampling happens later on the timeline, so nothing here hides what it measures.
public sealed class CaptureSource : IDisposable
{
    private readonly SpoolWriter spool;
    private readonly SourceMeter meter = new();
    private readonly ManualResetEventSlim ended = new(initialState: false);
    private readonly List<WasapiStream> replaced = [];
    private readonly RecordingPause pause;

    // What it heard before the pause zeroed it, for telling a silent program from a paused one.
    private SourceMeter delivered = new();
    private WasapiStream stream;
    private long listeningSince;
    private Handover? moving;
    private CaptureTarget listening;
    private bool running;
    private volatile bool discarded;
    private long endedAt;

    private CaptureSource(
        AudioChannel channel,
        CaptureTarget listening,
        StreamFormat format,
        FileInfo file,
        WasapiStream stream,
        SpoolWriter spool,
        RecordingPause pause)
    {
        Channel = channel;
        this.listening = listening;
        OpenedOn = listening;
        Format = format;
        File = file;
        this.stream = stream;
        this.spool = spool;
        this.pause = pause;
        Packets = new PacketTally(format);
    }

    public AudioChannel Channel { get; }

    public CaptureTarget Listening
    {
        get => Volatile.Read(ref listening);
        private set => Volatile.Write(ref listening, value);
    }

    public StreamFormat Format { get; }

    public CaptureTarget OpenedOn { get; }

    public FileInfo File { get; }

    public UtcTimestamp StartedAt { get; private set; }

    public PacketTally Packets { get; }

    public long Bytes => spool.Bytes;

    public LevelReading Loudest => meter.Loudest;

    public LevelReading Delivered => Volatile.Read(ref delivered).Loudest;

    public Duration ListeningFor =>
        Duration.FromTimeSpan(TimeProvider.System.GetElapsedTime(Volatile.Read(ref listeningSince)));

    public bool HasEnded => ended.IsSet;

    public UtcTimestamp? EndedAt => Volatile.Read(ref endedAt) is var moment && moment != 0
        ? UtcTimestamp.FromUnixMilliseconds(moment)
        : null;

    public LevelReading Level() => meter.Read();

    // Moves the channel onto another stream without a gap in the spool: the new stream is
    // started and the move written down (sayingSo) before the old one is stopped. A loopback hands
    // its clock-placed sequence on; a microphone's new device starts a new stretch with its format.
    internal void Switch(CaptureTarget destination, Action sayingSo)
    {
        var placedBy = stream.Positions;

        WasapiStream next;
        try
        {
            next = destination.Open(placedBy);
        }
        catch (COMException refused)
        {
            throw new AudioCaptureException($"Windows would not record '{destination.Name}': {refused.Message}", refused);
        }

        var handover = new Handover(Ended);
        Interlocked.Exchange(ref moving, handover)?.Retire();

        try
        {
            var taking = StreamFormat.Of(next.WaveFormat);
            Levels.EnsureSupported(taking);

            if (placedBy is not null && taking != Format)
            {
                throw new AudioCaptureException(
                    $"'{destination.Name}' hands over {taking} and the {Channel} recording is "
                    + $"{Format}, so it cannot carry on placing it: what is already recorded and "
                    + "what would follow it would be two different sources in one stretch.");
            }

            Underway(next, placedBy is null ? taking : null, handover);
            sayingSo();
        }
        catch (Exception refused)
        {
            DeviceRelease.DisposeQuietly(next);
            if (refused is COMException)
            {
                throw new AudioCaptureException($"Windows would not record '{destination.Name}': {refused.Message}", refused);
            }

            throw;
        }

        var previous = stream;

        Volatile.Write(ref endedAt, 0);
        ended.Reset();
        Listening = destination;

        Volatile.Write(ref listeningSince, TimeProvider.System.GetTimestamp());
        Volatile.Write(ref delivered, new SourceMeter());

        Volatile.Write(ref stream, next);

        try
        {
            handover.TookOver();
        }
        finally
        {
            previous.Stop();
            previous.Stopped();
            previous.Dispose();
            replaced.Add(previous);
        }
    }

    internal void AskToStop()
    {
        if (!running)
        {
            return;
        }

        running = false;
        stream.Stop();
    }

    // A stream that will not stop keeps its spool open: its thread may still be writing through it.
    internal void Finish()
    {
        if (!stream.Stopped())
        {
            throw new AudioDeviceWedgedException(
                $"The {Channel} stream on '{Listening.Name}' did not stop within "
                + $"{CaptureLoop.StopsWithin.TotalSeconds:0} seconds. Its {Bytes} bytes of audio "
                + $"are in '{File.Name}' and stay there, and nothing it is still using is taken "
                + "away from it while it is in there.");
        }

        spool.Flush();
    }

    public void Dispose()
    {
        foreach (var earlier in replaced)
        {
            DeviceRelease.DisposeQuietly(earlier);
        }

        try
        {
            stream.Dispose();
        }
        finally
        {
            if (!stream.Abandoned && !replaced.Exists(earlier => earlier.Abandoned))
            {
                try
                {
                    spool.Dispose();
                }
                finally
                {
                    ended.Dispose();
                }
            }

            running = false;
        }
    }

    // A source that never became a recording takes its spool with it, unless a wedged thread still
    // holds it; then Ended erases it once that thread comes back.
    internal void Discard()
    {
        discarded = true;
        LetGo();

        if (!stream.Abandoned)
        {
            BlockSpool.Erase(File);
        }
    }

    internal void LetGo()
    {
        try
        {
            Dispose();
        }
        catch (Exception letGo) when (letGo is IOException or UnauthorizedAccessException or COMException)
        {
        }
    }

    internal static CaptureSource Open(CaptureTarget listening, FileInfo file, RecordingPause pause)
    {
        var channel = listening.Channel;

        WasapiStream? stream = null;
        SpoolWriter? spool = null;
        CaptureSource? source = null;

        void LetGo()
        {
            if (source is not null)
            {
                source.Discard();
                return;
            }

            DeviceRelease.DisposeQuietly(stream);
            DeviceRelease.DisposeQuietly(spool);

            if (spool is not null)
            {
                BlockSpool.Erase(file);
            }
        }

        try
        {
            stream = listening.Open(positions: null);
            var format = StreamFormat.Of(stream.WaveFormat);
            Levels.EnsureSupported(format);

            spool = SpoolWriter.Create(file, channel, format);

            source = new CaptureSource(channel, listening, format, file, stream, spool, pause);
            source.Underway(stream);
            source.StartedAt = UtcTimestamp.From(TimeProvider.System.GetUtcNow());
            Volatile.Write(ref source.listeningSince, TimeProvider.System.GetTimestamp());
            source.running = true;
            return source;
        }
        catch (COMException refused)
        {
            LetGo();
            throw new AudioCaptureException($"Windows would not record '{listening.Name}': {refused.Message}", refused);
        }
        catch (AudioDeviceWedgedException wedged)
        {
            LetGo();
            throw new AudioDeviceWedgedException(
                $"'{listening.Name}' did not start the {channel} recording and did not refuse it "
                + $"either, so nothing was recorded. {wedged.Message}",
                wedged);
        }
        catch
        {
            LetGo();
            throw;
        }
    }

    // seam: the format a new device's first packet declares, so the spool starts a new stretch.
    private void Underway(WasapiStream starting, StreamFormat? seam = null, Handover? handover = null)
    {
        var arriving = StreamFormat.Of(starting.WaveFormat);
        var opening = seam;

        starting.Start(
            packet =>
            {
                if (ReferenceEquals(Volatile.Read(ref stream), starting))
                {
                    Captured(starting.Place(packet), arriving, ref opening);
                }
            },
            stopped =>
            {
                if (ReferenceEquals(Volatile.Read(ref stream), starting))
                {
                    Ended(stopped);
                    return;
                }

                handover?.Ended(stopped);
            });
    }

    // Runs on the capture thread for every block: the pause zeroes it, the meters read it, and it
    // goes to the spool before the next block is drained.
    private void Captured(CapturePacket packet, StreamFormat arriving, ref StreamFormat? opening)
    {
        if (Interlocked.Exchange(ref opening, null) is { } stretch)
        {
            packet = packet with { Opening = stretch };
        }

        var heard = pause.Reaching(packet);
        var level = Levels.Peak(heard.Samples.Span, arriving);

        Packets.Add(heard);
        meter.Add(level);
        Volatile.Read(ref delivered).Add(ReferenceEquals(heard, packet) ? level : Levels.Peak(packet.Samples.Span, arriving));

        spool.Write(heard);
    }

    private void Ended(Exception? endedWith)
    {
        Volatile.Write(ref endedAt, TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds());
        ended.Set();

        if (discarded && stream.Abandoned)
        {
            DeviceRelease.DisposeQuietly(spool);
            BlockSpool.Erase(File);
        }
    }
}
