using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Nodex;

namespace MeetingTranscriber.App.Services;

// Nodex is optional, like Claude Code: nothing is synced until a URL and a key are kept, and nothing
// else depends on it.
public sealed class NodexService(NodexAccess access, INotificationService notifications, TimeProvider clock) : INodexService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(1) };

    public NodexAccount? Account() => access.Read();

    public void Keep(NodexAccount account) => access.Keep(account);

    public void Forget() => access.Forget();

    public NodexStanding? Standing(DirectoryInfo root)
    {
        if (!CorpusDatabase.HoldsACorpus(root))
        {
            return null;
        }

        using var context = CorpusDatabase.OpenReadOnly(root);
        return NodexOutbox.Standing(context);
    }

    public int QueueEverySummarised(DirectoryInfo root)
    {
        using var context = CorpusDatabase.Open(root);
        return NodexOutbox.QueueEverySummarised(context, UtcTimestamp.From(clock.GetUtcNow()));
    }

    // A refused key is said once, on the window's thread; the marks wait for a new key.
    public Task SyncAsync(DirectoryInfo root, CancellationToken stopping) => NodexSync.RunAsync(
        root,
        access.Read,
        account => new NodexMcpNotes(account, _http),
        clock,
        () => _ = App.MainWindow.DispatcherQueue.TryEnqueue(() => notifications.Error("Settings_NodexRefusedTheKey".GetLocalized())),
        stopping);
}
