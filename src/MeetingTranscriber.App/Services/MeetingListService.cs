using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;
using MeetingTranscriber.Recording.Recovery;

namespace MeetingTranscriber.App.Services;

public sealed record MeetingList(IReadOnlyList<MeetingWithProgress> Meetings, IReadOnlyList<WaitingRecording> Waiting)
{
    public static MeetingList Empty { get; } = new([], []);
}

public sealed class MeetingListService(TimeProvider clock) : IMeetingListService
{
    public MeetingList? Read(DirectoryInfo root)
    {
        if (!CorpusDatabase.HoldsACorpus(root))
        {
            return null;
        }

        using var context = CorpusDatabase.Open(root);
        return new(new MeetingJobs(context, clock).Listed(), WaitingRecordings.In(context));
    }

    public IReadOnlyList<MeetingFound> Search(DirectoryInfo root, string typed)
    {
        if (!CorpusDatabase.HoldsACorpus(root))
        {
            return [];
        }

        using var context = CorpusDatabase.Open(root);
        return MeetingSearch.Find(context, typed);
    }

    public MeetingsWatch Watch(DirectoryInfo root) => new(root, clock);

    // Queues the next stage: a transcription sends the audio to Deepgram and spends credits.
    public void Take(DirectoryInfo root, Guid meeting) => Work(root, work => work.Take(meeting));

    public void Decline(DirectoryInfo root, Guid meeting) => Work(root, work => work.Decline(meeting));

    // Sends again what stopped on a person, including a transcription a restart found running,
    // which Deepgram may already have charged once.
    public void TryAgain(DirectoryInfo root, Guid meeting) => Work(root, work => work.TryAgain(meeting));

    public bool Discard(DirectoryInfo root, string folder)
    {
        using var context = CorpusDatabase.Open(root);
        var waiting = Find(context, folder);
        waiting?.Spooled.Discard();
        return waiting is not null;
    }

    public bool Keep(DirectoryInfo root, string folder)
    {
        using var context = CorpusDatabase.Open(root);

        if (Find(context, folder) is not { } waiting)
        {
            return false;
        }

        WaitingRecordings.Recover(context, waiting, UtcTimestamp.From(clock.GetUtcNow()));
        return true;
    }

    private void Work(DirectoryInfo root, Action<MeetingJobs> act)
    {
        using var context = CorpusDatabase.Open(root);
        act(new MeetingJobs(context, clock));
    }

    private static WaitingRecording? Find(CorpusDbContext context, string folder) =>
        WaitingRecordings.In(context).FirstOrDefault(other =>
            string.Equals(other.Folder.FullName, folder, StringComparison.OrdinalIgnoreCase));
}
