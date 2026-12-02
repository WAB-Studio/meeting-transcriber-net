using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording.Recorder;

// One meeting being recorded: what the record button presses. Every rule is in MeetingRecordings
// or the audio engine; what lives here is the ordering. It holds the corpus it was handed until
// the meeting is stopped, and does not own it. Moves and Stop wait on devices: not on a UI thread.
public sealed class MeetingRecording : IDisposable
{
    private readonly CorpusDbContext corpus;
    private readonly CaptureSession session;
    private bool stopped;

    private MeetingRecording(CorpusDbContext corpus, CaptureSession session, Guid meetingId, DirectoryInfo spool)
    {
        this.corpus = corpus;
        this.session = session;
        MeetingId = meetingId;
        Spool = spool;
    }

    public DirectoryInfo Spool { get; }

    public Guid MeetingId { get; }

    public SpoolCard Card => session.Card;

    public IReadOnlyList<CaptureSource> Sources => session.Sources;

    public CaptureMode Mode => session.Mode;

    public bool IsPaused => session.IsPaused;

    public AudioProcess? FollowingNow =>
        (session.On(AudioChannel.Loopback).Listening as CaptureTarget.Program)?.Process;

    // The meeting exists and its folder is claimed before either device opens, and the claim goes
    // straight to the session, so no launch sweep can find the folder unheld in between. A device
    // refusing leaves a meeting with no audio, which the sweep removes.
    public static MeetingRecording Start(
        CorpusDbContext corpus,
        string language,
        AudioDevice microphone,
        AudioProcess? follow,
        UtcTimestamp now)
    {
        var prepared = MeetingRecordings.Open(corpus, language, now);
        var claimed = prepared.HandOverClaim();
        var session = CaptureSession.StartUnder(claimed, prepared.MeetingId, microphone, follow);

        try
        {
            MeetingRecordings.Began(corpus, session.Card);
        }
        catch
        {
            // The devices are recording, so the meeting is happening: letting go keeps the blocks,
            // and the card beside them can write the run's row again on recovery.
            LetGoOf(session);
            throw;
        }

        return new MeetingRecording(corpus, session, prepared.MeetingId, prepared.Spool);
    }

    public bool IsProgramSilent() => session.IsProgramSilent();

    public bool HasProgramExited() => session.HasProgramExited();

    public void RecordWholeMachine() => session.RecordWholeMachine();

    public void FollowProgram(AudioProcess program) => session.FollowProgram(program);

    public void ReopenMicrophone() => session.ReopenMicrophone();

    public void RecordFrom(AudioDevice microphone) => session.RecordFrom(microphone);

    public void Pause() => session.Pause();

    public void Resume() => session.Resume();

    public Duration PausedFor(UtcTimestamp now) => session.PausedFor(now);

    // The devices, the spool files and the folder's mark are let go of however the stop went,
    // before the spools are read: a spool still open is one Finish refuses. If finishing throws,
    // the meeting is finished again later from the blocks, which recovery offers.
    public FinishedRecording Stop(UtcTimestamp now, IProgress<SavingWork>? told = null)
    {
        told?.Report(SavingWork.LettingTheSourcesGo);
        stopped = true;

        try
        {
            session.Stop();
        }
        catch
        {
            LetGoOf(session);
            throw;
        }

        session.Dispose();

        return MeetingRecordings.Finish(corpus, MeetingId, now, told);
    }

    // Lets the devices go without finishing: what is on disk comes back as a recording waiting.
    public void Dispose()
    {
        if (!stopped)
        {
            stopped = true;
            session.Dispose();
        }
    }

    // Keeps a handle that would not close from replacing the failure already on its way up.
    private static void LetGoOf(CaptureSession session)
    {
        try
        {
            session.Dispose();
        }
        catch
        {
        }
    }
}
