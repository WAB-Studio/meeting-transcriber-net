using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Recording;

/// <summary>
/// One piece of work a launch owes the corpus: what it is called, and how it is done.
/// </summary>
/// <param name="Name">
/// What this piece of work is, said the way a person would say it. It is what a line reporting the
/// work is prefixed with, so it names the chore and never the type that does it.
/// </param>
/// <param name="Do">
/// The work, over a corpus root, answering with its own lines about what it did not manage. Every
/// chore in <see cref="StartupMaintenance.InOrder"/> already answers instead of throwing and already
/// has a list for that, so this is where the list is handed on rather than dropped.
/// </param>
public sealed record MaintenanceTask(string Name, Func<DirectoryInfo, IReadOnlyList<string>> Do);

/// <summary>What one launch's work came to: what ran, and everything the chores had to say.</summary>
/// <param name="Ran">
/// The chores that were reached and came back, in the order they ran. A chore that declined
/// something is here — declining is what a correct chore does — and a chore that threw is not.
/// </param>
/// <param name="Left">
/// Every line the chores produced, each prefixed with the chore that produced it: what a chore
/// declined, in its own words, plus the message of anything a chore threw. It is the two lists the
/// chores already build, in one place and with a name on each line — and it mixes a correct decline
/// with a real failure, which the class remarks say plainly rather than leave to be found.
/// </param>
public sealed record MaintenanceResult(IReadOnlyList<string> Ran, IReadOnlyList<string> Left);

/// <summary>
/// What a launch owes the corpus it just opened, as one ordered list, run one piece at a time.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why one thing and not two tasks.</b> These two used to be two detached <c>Task.Run</c>s
/// started next to each other by the application, over one SQLite corpus, one of them deleting
/// meeting rows while the other read them. Nothing sequenced them; they were held apart only by
/// which meetings each happened to touch and by SQLite's <c>busy_timeout</c>. That had a reachable
/// cost, and it is written down where it bites:
/// <see cref="MeetingsNobodyRecorded"/> takes the folder away before it opens the write
/// transaction that takes the row, so a launch where the render catch-up held the one write lock
/// past the timeout left a phantom meeting standing in the list for good — the folder was gone,
/// and the sweep finds folders, so no later launch could reach the row. Running them one after
/// another removes the launch's own way into that, which is what this is for. It does not remove
/// the failure: anything else writing to the corpus can still refuse that transaction, and a
/// second instance of this application is a second launch doing exactly this over the same corpus.
/// The ordering inside the sweep — the folder going before the row's commit — is what would close
/// it, and that is <see cref="MeetingsNobodyRecorded"/>'s to change, not this list's.
/// </para>
/// <para>
/// <b>The restart's jobs are first.</b> <see cref="RestartRecovery"/> is bounded by what a crash
/// left behind rather than by the disk, so it costs nothing to run before either sweep. It has to
/// run before anything reads the meetings list: a job it has not yet settled is a meeting a screen
/// would read as still being sent when the process that was sending it is gone. And it stops nothing
/// a live instance of this application is running — <see cref="RunnerLease"/> is what tells the two
/// apart.
/// </para>
/// <para>
/// <b>The sweep is ahead of the renders.</b> Both orders are correct; this one is
/// better twice over. A phantom meeting is visible in the meetings list — which
/// <see cref="MeetingsWatch"/> re-reads every two seconds — for the length of a sweep rather than
/// for the length of a whole catch-up, which on a corpus with a backlog is many meetings' worth of
/// file writes. And the render pass then reads a corpus with nothing about to vanish out from
/// under it, which is the independence that used to be assumed, now stated by the order.
/// <b>What it costs</b> is that a render now waits out a full sweep. A sweep is one walk of the
/// spool root and then, per folder that holds no recording, a stat, a row lookup, the unlinking of
/// what a press leaves, and one short transaction — no file is read and nothing is hashed. That is
/// bounded by the spool root's folder count and normally finds nothing to do, and nothing on screen
/// waits on a render — a rendered file says nothing about the stage a meeting is at — so the delay
/// is invisible.
/// </para>
/// <para>
/// <b>The cost that is not a delay</b>, said plainly because serializing is what introduced it: a
/// chore that never comes back now starves every chore behind it, for that whole launch, and
/// nothing says so. Two detached tasks failed independently; one list fails as a list. What is
/// bounded above is the work, not the time — a spool root on a volume that has gone away answers a
/// syscall whenever Windows decides to. Nothing here puts a clock on a chore, and deliberately: a
/// deadline that fired mid-delete would be this list tearing up a sweep it cannot see inside, and
/// the launch it would rescue is one the next launch does over anyway.
/// </para>
/// <para>
/// <b>What a third chore inherits.</b> It goes in <see cref="InOrder"/>, at whichever position lets
/// it pay for what the cost of the chores in front of it settles first — the restart's sweep above
/// is not last for exactly this reason — and that is the whole of what adding one means: it runs
/// alone, on the calling thread, and it does not have to absorb what it throws because
/// <see cref="RunIn(DirectoryInfo, IReadOnlyList{MaintenanceTask})"/> does that for it. Its own report
/// reaches <see cref="MaintenanceResult.Left"/> with its name on it without it arranging anything. Nobody
/// adding one has to reason about the ones already there.
/// </para>
/// <para>
/// <b>The report is built and nobody reads it yet.</b> The one caller drops the
/// <see cref="MaintenanceResult"/>, exactly as it already dropped the <see cref="MeetingsSwept"/> and the
/// <see cref="PendingRendersResult"/> — why nobody is told is argued on <see cref="PendingRenders"/> and on
/// <see cref="MeetingsNobodyRecorded"/>, and is not re-argued here. What building it buys today is
/// that the tests below are its reader, and that every line a chore was already producing
/// arrives in one list under the name of the chore that produced it.
/// </para>
/// <para>
/// <b>What it does not buy, so nobody builds on it believing otherwise.</b>
/// <see cref="MaintenanceResult.Left"/> is flat, and the two kinds of line in it are not alike: a folder a
/// capture is holding is a decline, which a healthy launch produces every time somebody is
/// recording, and a response the parser can never read is a failure. Only the chore's name tells
/// them apart. A line on the window driven straight off this list would say something went wrong on
/// an ordinary launch. Telling the two apart is the screen decision every chore that reports one
/// already records as owed, and whoever takes it splits this list — one place to split, rather than
/// two lists to find.
/// </para>
/// <para>
/// Synchronous, on the caller's thread, and it starts nothing. Which thread this goes on is the
/// application's decision and stays there, the same split <c>docs/layout.md</c> already states for
/// the renders: the rule lives where a build agent runs it, and what the application holds is the
/// call and the thread it goes on. <c>JobRunner</c> is not one of these chores: the application
/// starts its pump after this list returns, on the same thread that ran it.
/// </para>
/// </remarks>
public static class StartupMaintenance
{
    /// <summary>
    /// What a launch owes the corpus, in the order it is owed. The order is the point: see the
    /// class remarks for why the restart's jobs are first, why the sweep comes ahead of the
    /// renders, and what each costs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All four names are report strings and none reaches a screen, so they are written here
    /// rather than in the catalogue a person reads. If a launch report is ever said out loud, that
    /// is the decision <see cref="PendingRenders"/> and <see cref="MeetingsNobodyRecorded"/> already
    /// record as owed, and it needs words in the catalogue rather than these.
    /// </para>
    /// <para>
    /// <b>The restart's jobs.</b> Ahead of both sweeps, for the reason the class remarks give: the
    /// meetings list depends on it being settled, and it costs nothing to run first.
    /// </para>
    /// <para>
    /// <b>The sweep.</b> At launch, because a start is where the folders left by every press before
    /// this one are sitting, and because hanging it on the meetings list would tie it to how often
    /// somebody looks. It is not because a launch is quiet: the window is already up and somebody
    /// can press record while this runs. What keeps that safe is the mark the press holds over its
    /// folder, from the moment the folder is made rather than from the moment a device opens, which
    /// the sweep's delete runs into rather than asks about — <see cref="MeetingsNobodyRecorded"/>
    /// says how, and it is the sweep's rule and not this list's. A drawer opened inside the second
    /// it takes reads one phantom meeting that is gone by the next start, which is the list this
    /// fixes rather than a new defect.
    /// </para>
    /// <para>
    /// <b>The meetings somebody deleted.</b> Second, after the restart's jobs and before the sweep and
    /// the renders. A deletion a crash cut short leaves a meeting on its way out, a folder with
    /// nobody's row or a file renamed aside, and every chore behind this one reads the meetings: the
    /// sweep walks folders and the renders read rows and the files under them. Finishing the
    /// deletions first means neither meets a meeting that is half gone. It is bounded by what a
    /// crash left, which is nothing on almost every launch, so it costs the sweep nothing to wait.
    /// <see cref="MeetingRemoval.FinishIn"/> says how it tells a deletion that committed from one
    /// that did not.
    /// </para>
    /// <para>
    /// <b>The renders.</b> Here, and not on the meetings screen opening. The response arriving is
    /// what puts a meeting in this state, and launch is where the application learns of one that
    /// arrived while it was closed. <c>JobRunner</c> files what it sends through <c>MeetingIntake</c>,
    /// which renders on the way in — but filing and rendering are not one write, so a call whose
    /// response was filed and whose render then failed leaves exactly the state this chore has
    /// always existed to find. Hanging it on the screen instead would tie the work to how often
    /// somebody looks at a list, which is not what decides the files.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<MaintenanceTask> InOrder { get; } =
    [
        new MaintenanceTask(
            "the jobs a restart found running",
            root => RestartRecovery.RecoverIn(root).Left),
        new MaintenanceTask(
            "the meetings somebody deleted",
            root => MeetingRemoval.FinishIn(root)),
        new MaintenanceTask(
            "the meetings nobody recorded",
            root => MeetingsNobodyRecorded.SweepIn(root).Left),
        new MaintenanceTask(
            "the renders nobody asked for",
            root => PendingRenders.RenderAll(root, TimeProvider.System).CouldNotRender),
    ];

    /// <summary>
    /// Does everything a launch owes the corpus in <paramref name="root"/>, in the stated order.
    /// </summary>
    /// <param name="root">The corpus root.</param>
    public static MaintenanceResult RunIn(DirectoryInfo root) => RunIn(root, InOrder);

    /// <summary>
    /// Does <paramref name="chores"/> over the corpus in <paramref name="root"/>, one at a time, in
    /// the order they are given.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Public because the list's own rules have to be provable, and this is the only seam.</b>
    /// The one-argument overload above is what a launch calls, and <see cref="InOrder"/> is what it
    /// runs; nothing in the product passes its own list. What passing one buys is a chore that can
    /// be made to throw, to hang on to a thread id, or to report a line on demand — none of which
    /// any real chore will do — so the order, the one-at-a-time and the boundary below are held
    /// by tests rather than asserted in prose. There is no <c>InternalsVisibleTo</c> in this
    /// repository, so the seam is public or it does not exist.
    /// </para>
    /// <para>
    /// A chore that threw does not stop the ones behind it, and its message lands in
    /// <see cref="MaintenanceResult.Left"/> under its name instead. Said honestly: no chore in
    /// <see cref="InOrder"/> can reach this <c>catch</c>, because all four absorb everything but
    /// running out of memory past their argument checks — so what it is for is a defect in one of
    /// them and, mostly, a fifth chore that does not exist yet and does not have to argue the
    /// boundary for itself. That is inherited machinery, not a defence against anything the four
    /// real chores do today.
    /// </para>
    /// <para>
    /// Running out of memory is the exception that leaves, which is the same closed exclusion all
    /// four existing chores state for themselves: attempting the rest of a launch under the pressure
    /// that just refused one is building the next attempt out of the same exhaustion. What that
    /// buys is precisely the chores behind it not being attempted — it is not a way of ending the
    /// application, because the one caller discards the task and nobody observes what escapes.
    /// </para>
    /// </remarks>
    /// <param name="root">The corpus root.</param>
    /// <param name="chores">What to do, in the order to do it.</param>
    public static MaintenanceResult RunIn(DirectoryInfo root, IReadOnlyList<MaintenanceTask> chores)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(chores);

        var ran = new List<string>();
        var left = new List<string>();

        foreach (var chore in chores)
        {
            try
            {
                foreach (var line in chore.Do(root))
                {
                    left.Add($"{chore.Name}: {line}");
                }

                ran.Add(chore.Name);
            }
            catch (Exception thrown) when (Absorbable(thrown))
            {
                left.Add($"{chore.Name}: {thrown.Message}");
            }
        }

        return new MaintenanceResult(ran, left);
    }

    /// <summary>
    /// True when carrying on with the rest of a launch is the lesser harm. The one that is not is a
    /// heap that is gone.
    /// </summary>
    /// <remarks>
    /// Spelled here rather than shared, like every other copy of it in this repository, and that is
    /// deliberate: the expression is one line and the argument is different at every site, which is
    /// what each of those sites writes out at length. A shared name would promise one reason that
    /// none of them actually has, and the next site to need it would inherit an argument instead of
    /// making one. The argument here is that a launch is work nobody is waiting on: a chore that
    /// went wrong is one the next start does again, and nothing it was owed is worth giving up the
    /// rest of the launch for.
    /// </remarks>
    private static bool Absorbable(Exception thrown) => thrown is not OutOfMemoryException;
}
