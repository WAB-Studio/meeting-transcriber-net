using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Recording.Recovery;

using Microsoft.Extensions.Hosting;

namespace MeetingTranscriber.App.Services;

// Runs queued jobs, and the Nodex sync beside them, in the background: a transcription job is what sends audio to Deepgram and
// spends credits. A job a restart found running waits for a person instead of being sent again.
// The host runs it for as long as the application runs; opening or moving a corpus restarts or
// pauses it in between.
public sealed class JobRunnerWorker(
    AppSession session, DeepgramTranscriptionService deepgram, IClaudeCodeService claudeCode, INodexService nodex, TimeProvider clock)
    : BackgroundService, IJobRunnerService
{
    private CancellationToken _stopping = new(canceled: true);
    private CancellationTokenSource? _work;
    private Task _pump = Task.CompletedTask;

    public void Restart()
    {
        _work?.Cancel();

        if (_stopping.IsCancellationRequested || session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var work = _work = CancellationTokenSource.CreateLinkedTokenSource(_stopping);

        _pump = Task.Run(async () =>
        {
            StartupMaintenance.RunIn(folder);
            await Task.WhenAll(
                JobRunner.RunAsync(folder, clock, deepgram.Sending(), JobRunner.PollInterval, work.Token, claudeCode.Provider()),
                nodex.SyncAsync(folder, work.Token)).ConfigureAwait(false);
        });
    }

    public async Task PauseAsync()
    {
        _work?.Cancel();
        await _pump.ConfigureAwait(false);
    }

    // Never resumes on the window's thread, which is blocked while the host stops.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        Restart();

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        await PauseAsync().ConfigureAwait(false);
    }
}
