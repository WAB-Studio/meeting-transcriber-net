using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Capture;

// Both sources of one recording, open together: channel 0 is the loopback (one program's tree
// or the whole machine), channel 1 the microphone. Both or neither: a session that cannot open
// its second source lets the first go. Whole machine instead of a program is only ever a person's
// choice, never a fallback, because it puts every notification and application into the file.
public sealed class CaptureSession : IDisposable
{
    // How long a channel may be off a device before the follower looks for what Windows replaced
    // it with: a person's number for missing audio, not a measurement.
    private static readonly TimeSpan Looks = TimeSpan.FromSeconds(2);

    private readonly CaptureSource[] sources;
    private readonly RecordingPause pause;
    private readonly DirectoryInfo folder;
    private readonly CaptureMark capturing;
    private readonly Lock pausing = new();

    // Everything that moves a channel or ends the recording takes it, the device follower included.
    private readonly Lock gate = new();

    private readonly CancellationTokenSource stopping = new();

    private readonly Dictionary<AudioChannel, (string Device, long Packets)> followed = [];

    private readonly ProgramWatch channelZero = new();

    private Thread? following;
    private bool followingCameBack;
    private bool over;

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

    public bool IsPaused => pause.IsPaused;

    public static CaptureSession Start(
        DirectoryInfo folder,
        Guid meetingId,
        AudioDevice microphone,
        AudioProcess? follow = null)
    {
        folder.Create();
        BlockSpool.EnsureNothingRecordedIn(folder);

        return StartUnder(CaptureMark.Take(folder), meetingId, microphone, follow);
    }

    // Takes over a claim already held on the folder, and lets it go if the devices never open.
    public static CaptureSession StartUnder(
        CaptureMark claimed,
        Guid meetingId,
        AudioDevice microphone,
        AudioProcess? follow = null)
    {
        try
        {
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
            CaptureTarget[] targets = [CaptureTarget.Loopback(follow), new CaptureTarget.Microphone(microphone)];
            foreach (var target in targets)
            {
                try
                {
                    opened.Add(CaptureSource.Open(target, BlockSpool.FileFor(folder, target.Channel), pause));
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

        // Written once, from what actually opened, and never rewritten: moves go to SpoolChanges.
        var card = new SpoolCard(
            meetingId,
            Guid.NewGuid(),
            opened.Min(source => source.StartedAt),
            CapturedAudio.Profile,
            ObtainedAs(opened[0].Listening),
            [.. opened.Select(source => new SpooledSource(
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
        session.following = new Thread(session.Watching) { IsBackground = true, Name = "capture follows the device" };
        session.following.Start();
        return session;
    }

    public void RecordFrom(AudioDevice microphone)
    {
        lock (gate)
        {
            EnsureRunning(AudioChannel.Microphone);

            var mine = On(AudioChannel.Microphone);
            if (!mine.HasEnded
                && mine.Listening is CaptureTarget.Microphone on
                && on.Device.Id == microphone.Id)
            {
                throw new AudioCaptureException(
                    $"The {AudioChannel.Microphone} channel is already recording '{microphone.Name}'.");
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

            Move(AudioChannel.Microphone, mine.Listening, (mine.Listening as CaptureTarget.Microphone)?.Device.Id);
        }
    }

    // The new stream is opened first and the move written to SpoolChanges before the old stream
    // is let go, so a folder never names a move that did not happen.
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

    private void Watching()
    {
        while (!stopping.Token.WaitHandle.WaitOne(Looks))
        {
            try
            {
                FollowWhateverReplacedIt();
            }
            catch (Exception)
            {
                // A device that will not open now is tried again on the next look.
            }
        }
    }

    // A microphone Windows took away is followed onto its new default at once: the person is
    // mid-sentence. Channel 0 is never moved on its own. The same endpoint is not reopened again
    // and again once reopening it brought nothing.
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
            if (over || !Went(waiting))
            {
                return;
            }

            if (followed.TryGetValue(waiting.Channel, out var last)
                && waiting.Packets.Packets == last.Packets
                && string.Equals(replacement.Id, last.Device, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            followed[waiting.Channel] = (replacement.Id, waiting.Packets.Packets);
            Move(waiting.Channel, new CaptureTarget.Microphone(replacement), replacement.Id);
        }
    }

    private static bool Went(CaptureSource source) => source.HasEnded && source.Listening is CaptureTarget.Microphone;

    public void Pause() => Mark(PauseMark.Paused);

    public void Resume() => Mark(PauseMark.Resumed);

    public Duration PausedFor(UtcTimestamp now) => pause.PausedFor(now);

    // The line is written before the gate changes, so a pause pauses.jsonl does not hold never happens.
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

    public CaptureSource On(AudioChannel channel) => Array.Find(sources, source => source.Channel == channel)!;

    // Stopping asks both streams to stop, then waits each out within its deadline and flushes its
    // spool. The spools stay on disk, complete; the meeting is made from them afterwards.
    public void Stop()
    {
        lock (gate)
        {
            over = true;
        }

        StopFollowing();

        var failures = new List<Exception>();
        foreach (var step in sources.Select(source => (Action)source.AskToStop).Concat(sources.Select(source => (Action)source.Finish)))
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

        if (failures.Count > 0)
        {
            throw failures.Count == 1 && failures[0] is AudioCaptureException only
                ? only
                : new AudioCaptureException(string.Join(" ", failures.Select(failure => failure.Message)), failures[0]);
        }
    }

    // Lets the devices, the spool files and the folder's mark go, whatever the stop did.
    public void Dispose()
    {
        lock (gate)
        {
            over = true;
        }

        try
        {
            StopFollowing();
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

    private void StopFollowing()
    {
        if (following is null)
        {
            return;
        }

        stopping.Cancel();
        followingCameBack = following.Join(CaptureLoop.StopsWithin);
        following = null;
    }

    private static CaptureMode ObtainedAs(CaptureTarget others) => others.Mode!.Value;
}
