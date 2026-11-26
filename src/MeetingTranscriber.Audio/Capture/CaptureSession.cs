using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Capture;

public sealed class CaptureSession : IDisposable
{
    private readonly CaptureSource[] sources;
    private readonly RecordingPause pause;
    private readonly DirectoryInfo folder;
    private readonly Lock pausing = new();

    private readonly Lock gate = new();

    private static readonly TimeSpan Looks = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource stopping = new();

    private readonly Dictionary<AudioChannel, (string Device, long Packets)> followed = [];

    private readonly ProgramWatch channelZero = new();

    private Thread? following;
    private bool followingCameBack;
    private bool over;

    private readonly CaptureMark capturing;

    private CaptureSession(
        CaptureSource[] sources,
        SpoolCard card,
        RecordingPause pause,
        DirectoryInfo folder,
        CaptureMark capturing)
    {
        this.sources = sources;
        this.pause = pause;
        this.folder = folder;
        this.capturing = capturing;
        Card = card;
    }

    public IReadOnlyList<CaptureSource> Sources => sources;

    public SpoolCard Card { get; }

    public CaptureMode Mode => ObtainedAs(On(AudioChannel.Loopback).Listening);

    public static CaptureSession Start(
        DirectoryInfo folder,
        Guid meetingId,
        AudioDevice microphone,
        AudioProcess? follow = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(microphone);

        folder.Create();

        BlockSpool.EnsureNothingRecordedIn(folder);

        return StartUnder(CaptureMark.Take(folder), meetingId, microphone, follow);
    }

    public static CaptureSession StartUnder(
        CaptureMark claimed,
        Guid meetingId,
        AudioDevice microphone,
        AudioProcess? follow = null)
    {
        ArgumentNullException.ThrowIfNull(claimed);

        try
        {
            ArgumentNullException.ThrowIfNull(microphone);

            BlockSpool.EnsureNothingRecordedIn(claimed.Folder);

            return Opening(claimed.Folder, meetingId, microphone, follow, claimed);
        }
        catch
        {
            claimed.Dispose();
            throw;
        }
    }

    private static CaptureSession Opening(
        DirectoryInfo folder,
        Guid meetingId,
        AudioDevice microphone,
        AudioProcess? follow,
        CaptureMark capturing)
    {
        var opened = new List<CaptureSource>();

        var pause = new RecordingPause();

        try
        {
            foreach (var target in InChannelOrder(CaptureTarget.Loopback(follow), microphone))
            {
                try
                {
                    opened.Add(CaptureSource.Open(
                        target, BlockSpool.FileFor(folder, target.Channel), pause));
                }
                catch (AudioCaptureException cannot)
                    when (target is CaptureTarget.Program && cannot is not AudioDeviceWedgedException)
                {
                    throw new AudioCaptureException(
                        $"{cannot.Message} Nothing was recorded. Recording the whole machine "
                        + "instead is somebody's choice and not this one's: it puts notifications "
                        + "and every other application into the file.",
                        cannot);
                }
            }
        }
        catch
        {
            foreach (var source in opened)
            {
                source.Discard();
            }

            throw;
        }

        var card = new SpoolCard(
            meetingId,
            Guid.NewGuid(),
            opened.Min(source => source.StartedAt),
            CapturedAudio.Profile,
            ObtainedAs(opened.Single(source => source.Channel == AudioChannel.Loopback).Listening),
            [.. opened
                .OrderBy(source => CapturedAudio.IndexOf(source.Channel))
                .Select(source => new SpooledSource(
                    source.Channel,
                    source.Listening.Name,
                    (source.Listening as CaptureTarget.Microphone)?.Device.Id))]);

        try
        {
            SpoolManifest.Write(folder, card);
        }
        catch
        {
            foreach (var source in opened)
            {
                source.LetGo();
            }

            throw;
        }

        var session = new CaptureSession([.. opened], card, pause, folder, capturing);

        session.channelZero.Watch(session.On(AudioChannel.Loopback).Listening);

        session.Follow();
        return session;
    }

    public void RecordFrom(AudioDevice microphone)
    {
        ArgumentNullException.ThrowIfNull(microphone);

        lock (gate)
        {
            EnsureRunning(AudioChannel.Microphone);

            var mine = On(AudioChannel.Microphone);

            if (!mine.HasEnded
                && mine.Listening is CaptureTarget.Microphone on
                && on.Device.Id == microphone.Id)
            {
                throw new AudioCaptureException(
                    $"The {AudioChannel.Microphone} channel is already recording "
                    + $"'{microphone.Name}'.");
            }

            Move(AudioChannel.Microphone, new CaptureTarget.Microphone(microphone), microphone.Id);
        }
    }

    public bool IsProgramSilent()
    {
        var others = On(AudioChannel.Loopback);
        return SilentProgram.IsSilent(others.Listening, others.Delivered, others.ListeningFor);
    }

    public bool HasProgramExited() => channelZero.HasExited;

    public void RecordWholeMachine()
    {
        lock (gate)
        {
            EnsureRunning(AudioChannel.Loopback);

            var others = On(AudioChannel.Loopback);
            if (others.Listening is not CaptureTarget.Program)
            {
                throw new AudioCaptureException(
                    $"The {AudioChannel.Loopback} channel is already recording "
                    + $"'{others.Listening.Name}', which is the whole machine's audio.");
            }

            Move(AudioChannel.Loopback, new CaptureTarget.WholeMachine(), deviceId: null);
        }
    }

    public void FollowProgram(AudioProcess program)
    {
        ArgumentNullException.ThrowIfNull(program);

        lock (gate)
        {
            EnsureRunning(AudioChannel.Loopback);

            var others = On(AudioChannel.Loopback);
            if (!others.HasEnded
                && others.Listening is CaptureTarget.Program on
                && on.Process.Id == program.Id)
            {
                throw new AudioCaptureException(
                    $"The {AudioChannel.Loopback} channel is already following '{program}'.");
            }

            Move(AudioChannel.Loopback, new CaptureTarget.Program(program), deviceId: null);
        }
    }

    public void ReopenMicrophone()
    {
        lock (gate)
        {
            EnsureRunning(AudioChannel.Microphone);

            var mine = On(AudioChannel.Microphone);
            if (!mine.HasEnded)
            {
                return;
            }

            Move(
                AudioChannel.Microphone,
                mine.Listening,
                (mine.Listening as CaptureTarget.Microphone)?.Device.Id);
        }
    }

    private void Move(AudioChannel channel, CaptureTarget destination, string? deviceId)
    {
        var source = On(channel);
        var was = source.Listening.Name;

        source.Switch(destination, () => SpoolChanges.Append(
            folder,
            new SourceChanged(
                UtcTimestamp.From(TimeProvider.System.GetUtcNow()),
                channel,
                destination.Name,
                was,
                deviceId,
                destination.Mode)));

        if (channel == AudioChannel.Loopback)
        {
            channelZero.Watch(destination);
        }
    }

    private void EnsureRunning(AudioChannel channel)
    {
        if (over)
        {
            throw new AudioCaptureException(
                "This recording has been stopped, so there is nothing left to move: what its "
                + $"{channel} channel holds is what it recorded.");
        }
    }

    private void Follow()
    {
        following = new Thread(Watching)
        {
            IsBackground = true,
            Name = "capture follows the device",
        };

        following.Start();
    }

    private void Watching()
    {
        while (!stopping.Token.WaitHandle.WaitOne(Looks))
        {
            try
            {
                FollowWhateverReplacedIt();
            }
            catch (Exception left)
            {
                _ = left;
            }
        }
    }

    private void FollowWhateverReplacedIt()
    {
        CaptureSource? waiting;
        lock (gate)
        {
            waiting = over ? null : Array.Find(sources, Went);
        }

        if (waiting is null)
        {
            return;
        }

        var replacement = AudioDevices.Choose(AudioDevices.Microphones(), wanted: null);

        lock (gate)
        {
            if (over || !Went(waiting) || !WorthTrying(waiting, replacement))
            {
                return;
            }

            followed[waiting.Channel] = (replacement.Id, waiting.Packets.Packets);
            Move(waiting.Channel, new CaptureTarget.Microphone(replacement), replacement.Id);
        }
    }

    private static bool Went(CaptureSource source) =>
        ReplacedDevice.IsFollowed(source.Listening, source.HasEnded);

    private bool WorthTrying(CaptureSource source, AudioDevice replacement) =>
        !followed.TryGetValue(source.Channel, out var last)
        || ReplacedDevice.IsWorthTrying(
            replacement, last.Device, broughtNothing: source.Packets.Packets == last.Packets);

    public bool IsPaused => pause.IsPaused;

    public void Pause() => Mark(PauseMark.Paused);

    public void Resume() => Mark(PauseMark.Resumed);

    public Duration PausedFor(UtcTimestamp now) => pause.PausedFor(now);

    private void Mark(PauseMark kind)
    {
        lock (pausing)
        {
            if (pause.IsPaused == (kind == PauseMark.Paused))
            {
                return;
            }

            var when = UtcTimestamp.From(TimeProvider.System.GetUtcNow());
            RecordingPauses.Append(folder, new PauseLine(kind, MonotonicInstant.Now().Ticks, when));

            if (kind == PauseMark.Paused)
            {
                pause.Pause(when);
            }
            else
            {
                pause.Resume(when);
            }
        }
    }

    public CaptureSource On(AudioChannel channel) =>
        Array.Find(sources, source => source.Channel == channel)
        ?? throw new AudioContractException($"This capture has no {channel} source.");

    public void Stop()
    {
        lock (gate)
        {
            over = true;
        }

        Stopped();

        var failures = new List<Exception>();

        foreach (var source in sources)
        {
            Collect(source.AskToStop, failures);
        }

        foreach (var source in sources)
        {
            Collect(source.Finish, failures);
        }

        if (failures.Count == 1)
        {
            throw failures[0] as AudioCaptureException
                ?? new AudioCaptureException(failures[0].Message, failures[0]);
        }

        if (failures.Count > 1)
        {
            throw new AudioCaptureException(
                string.Join(" ", failures.Select(failure => failure.Message)), failures[0]);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            over = true;
        }

        try
        {
            Stopped();

            channelZero.Dispose();

            foreach (var source in sources)
            {
                source.AskToStop();
            }

            foreach (var source in sources)
            {
                source.LetGo();
            }

            if (followingCameBack)
            {
                stopping.Dispose();
            }
        }
        finally
        {
            capturing.Dispose();
        }
    }

    private void Stopped()
    {
        if (following is null)
        {
            return;
        }

        stopping.Cancel();
        followingCameBack = following.Join(CaptureLoop.StopsWithin);
        following = null;
    }

    private static void Collect(Action step, List<Exception> failures)
    {
        try
        {
            step();
        }
        catch (Exception failed)
        {
            failures.Add(failed);
        }
    }

    private static CaptureMode ObtainedAs(CaptureTarget others) =>
        others.Mode ?? throw new AudioContractException(
            $"The {AudioChannel.Loopback} channel is listening to '{others.Name}', which is not "
            + "something channel 0 is ever obtained as.");

    private static IEnumerable<CaptureTarget> InChannelOrder(
        CaptureTarget others,
        AudioDevice microphone) =>
        new CaptureTarget[] { new CaptureTarget.Microphone(microphone), others }
            .OrderBy(target => CapturedAudio.IndexOf(target.Channel));
}
