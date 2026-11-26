using MeetingTranscriber.Recording.Recovery;
using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.Services;

public sealed class JobRunnerService(
    AppSession session, DeepgramTranscriptionService deepgram, ClaudeCodeService claudeCode, TimeProvider clock)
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

            await JobRunner.RunAsync(
                folder,
                clock,
                deepgram.Sending(),
                JobRunner.PollInterval,
                work.Token,
                claudeCode.Provider()).ConfigureAwait(false);
        });
    }

    public async Task StopAsync()
    {
        _work?.Cancel();
        await _pump;
    }
}
