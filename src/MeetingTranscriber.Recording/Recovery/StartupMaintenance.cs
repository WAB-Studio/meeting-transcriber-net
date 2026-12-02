using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Recording.Recovery;

// What a launch owes the corpus after a crash or a close, run one chore at a time in this order
// on the caller's thread (never two detached tasks: the sweep deleting rows while renders held
// the write lock left phantom meetings for good).
//  1. Jobs a restart found running wait for a person: a charge may already have happened, so
//     nothing re-sends them. First, so no screen reads a job as still being sent.
//  2. Deletions a crash cut short are finished, so no later chore meets a half-gone meeting.
//  3. Meetings nobody recorded are swept, ahead of the renders so they vanish from the list soon.
//  4. Meetings whose files were never rendered are rendered.
// A chore that throws does not stop the ones behind it. What each declines is not reported anywhere.
public static class StartupMaintenance
{
    private static readonly Action<DirectoryInfo>[] InOrder =
    [
        root => RestartRecovery.RecoverIn(root),
        root => MeetingRemoval.FinishIn(root),
        root => UnrecordedMeetingSweep.SweepIn(root),
        root => PendingRenders.RenderAll(root, TimeProvider.System),
    ];

    public static void RunIn(DirectoryInfo root)
    {
        foreach (var chore in InOrder)
        {
            try
            {
                chore(root);
            }
            catch (Exception thrown) when (thrown is not OutOfMemoryException)
            {
                // The next launch does it again; nothing it was owed is worth the rest of this one.
            }
        }
    }
}
