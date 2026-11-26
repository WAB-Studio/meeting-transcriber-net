using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Recording.Recovery;

namespace MeetingTranscriber.App.Services;

// Runs queued jobs in the background: a transcription job is what sends audio to Deepgram and
// spends credits. A job a restart found running waits for a person instead of being sent again.
public sealed class JobRunnerService(
    AppSession session, DeepgramTranscriptionService deepgram, IClaudeCodeService claudeCode, TimeProvider clock) : IJobRunnerService
{
    private CancellationTokenSource? _work;
    private Task _pump = Task.CompletedTask;

    public void Start()
    {
        _work?.Cancel();

        if (session.Corpus?.Folder is not { } folder)
        {
            return;
        }

        var work = _work = new CancellationTokenSource();

        _pump = Task.Run(async () =>
        {
            StartupMaintenance.RunIn(folder);
            await JobRunner.RunAsync(folder, clock, deepgram.Sending(), JobRunner.PollInterval, work.Token, claudeCode.Provider()).ConfigureAwait(false);
        });
    }

    public async Task StopAsync()
    {
        _work?.Cancel();
        await _pump;
    }
}
