using System.Text;

using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording.Recovery;

namespace MeetingTranscriber.Recording;

// Tells a meetings list on screen that the corpus or the spool folder now says something else:
// the CLI, a second window or the job runner change stages nobody announces. It polls rather
// than watching files, because SQLite in WAL raises writes rather than commits and a running
// recording writes constantly. What it compares is every fact a row shows, never a spool's size.
public sealed class MeetingsWatch(DirectoryInfo corpus, TimeProvider clock) : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private const char Between = '\u001f';

    private readonly Lock gate = new();

    private string? told;
    private ITimer? timer;
    private bool letGo;

    public event EventHandler? Changed;

    public void Start()
    {
        lock (gate)
        {
            told = Snapshot();
        }

        timer = clock.CreateTimer(_ => Look(), state: null, Every, Every);
    }

    // What the list just drew, so a look only reports what differs from what is on screen.
    public void Seen(IReadOnlyList<MeetingWithProgress> meetings, IReadOnlyList<WaitingRecording> waiting)
    {
        var said = Describe(meetings, waiting);

        lock (gate)
        {
            told = said;
        }
    }

    public void Forget()
    {
        lock (gate)
        {
            told = null;
        }
    }

    // Waits out a look already running, so nothing is raised after this returns.
    public void Dispose()
    {
        letGo = true;
        timer?.Dispose();

        lock (gate)
        {
        }
    }

    // A look still running skips the next tick rather than queueing behind it.
    private void Look()
    {
        if (!gate.TryEnter())
        {
            return;
        }

        try
        {
            if (letGo)
            {
                return;
            }

            var says = Snapshot();
            if (says is null || says == told)
            {
                return;
            }

            told = says;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            told = null;
        }
        finally
        {
            gate.Exit();
        }
    }

    private string? Snapshot()
    {
        try
        {
            if (!CorpusDatabase.HoldsACorpus(corpus))
            {
                return string.Empty;
            }

            using var context = CorpusDatabase.OpenReadOnly(corpus);
            return Describe(new MeetingJobs(context, clock).Listed(), WaitingRecordings.In(context));
        }
        catch (Exception thrown) when (ScreenFailures.Reportable(thrown))
        {
            return null;
        }
    }

    private static string Describe(IReadOnlyList<MeetingWithProgress> meetings, IReadOnlyList<WaitingRecording> waiting)
    {
        var said = new StringBuilder();

        foreach (var entry in meetings)
        {
            said.Append(entry.Meeting.Id).Append(Between)
                .Append(entry.Meeting.Title).Append(Between)
                .Append(entry.Meeting.StartedAt).Append(Between)
                .Append(entry.Meeting.Duration).Append(Between)
                .Append(entry.Owed.Stage).Append(Between)
                .Append(entry.Owed.Standing).Append(Between);
        }

        foreach (var recording in waiting)
        {
            said.Append(recording.Folder.Name).Append(Between)
                .Append(recording.MeetingId).Append(Between)
                .Append(recording.Running).Append(Between)
                .Append(recording.BeingSaved).Append(Between)
                .Append(recording.NothingToDecideYet).Append(Between)
                .Append(recording.Unrecoverable?.Why).Append(Between);
        }

        return said.ToString();
    }
}
