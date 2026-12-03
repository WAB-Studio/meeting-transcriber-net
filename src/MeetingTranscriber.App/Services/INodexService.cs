using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.App.Services;

public interface INodexService
{
    NodexAccount? Account();

    void Keep(NodexAccount account);

    void Forget();

    // Null when the folder holds no corpus yet.
    NodexStanding? Standing(DirectoryInfo root);

    // How many meetings were queued.
    int QueueEverySummarised(DirectoryInfo root);

    // Until stopped, over one corpus.
    Task SyncAsync(DirectoryInfo root, CancellationToken stopping);
}
