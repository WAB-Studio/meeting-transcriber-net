using System.Text;

using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Recording;

public sealed class MeetingsWatch : IDisposable
{
    public static readonly TimeSpan HowOften = TimeSpan.FromSeconds(2);

    private const char Between = '\u001f';

    private readonly Lock gate = new();

    private readonly DirectoryInfo corpus;
    private readonly TimeProvider clock;
    private readonly TimeSpan every;

    private string? told;

    private ITimer? timer;
    private bool letGo;

    public MeetingsWatch(DirectoryInfo corpus, TimeProvider clock)
        : this(corpus, clock, HowOften)
    {
    }

    public MeetingsWatch(DirectoryInfo corpus, TimeProvider clock, TimeSpan every)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(every, TimeSpan.Zero);

        this.corpus = corpus;
        this.clock = clock;
        this.every = every;
    }

    public event EventHandler? Changed;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(letGo, this);

        if (timer is not null)
        {
            throw new InvalidOperationException("This watch over the meetings is already keeping.");
        }

        lock (gate)
        {
            told = WhatTheCorpusSaysIfItWill();
        }

        timer = clock.CreateTimer(_ => Look(), state: null, every, every);
    }

    public void TheListHasRead(
        IReadOnlyList<MeetingWithProgress> meetings, IReadOnlyList<WaitingRecording> waiting)
    {
        ArgumentNullException.ThrowIfNull(meetings);
        ArgumentNullException.ThrowIfNull(waiting);

        var said = WhatThatSays(meetings, waiting);

        lock (gate)
        {
            told = said;
        }
    }

    public void TheListCouldNotRead()
    {
        lock (gate)
        {
            told = null;
        }
    }

    public void Dispose()
    {
        letGo = true;
        timer?.Dispose();

        lock (gate)
        {
        }
    }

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

            var says = WhatTheCorpusSaysIfItWill();
            if (says is null || says == told)
            {
                return;
            }

            told = says;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception thrown) when (Absorbable(thrown))
        {
            _ = thrown;

            told = null;
        }
        finally
        {
            gate.Exit();
        }
    }

    private static bool Absorbable(Exception thrown) => thrown is not OutOfMemoryException;

    private string? WhatTheCorpusSaysIfItWill()
    {
        try
        {
            return WhatTheCorpusSays();
        }
        catch (Exception thrown) when (ScreenFailures.Reportable(thrown))
        {
            _ = thrown;
            return null;
        }
    }

    private string WhatTheCorpusSays()
    {
        if (!CorpusDatabase.HoldsACorpus(corpus))
        {
            return string.Empty;
        }

        using var context = CorpusDatabase.OpenReadOnly(corpus);

        return WhatThatSays(
            new MeetingJobs(context, clock).Listed(), WaitingRecordings.In(context));
    }

    private static string WhatThatSays(
        IReadOnlyList<MeetingWithProgress> meetings, IReadOnlyList<WaitingRecording> waiting)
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

