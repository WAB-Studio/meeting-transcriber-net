using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;

namespace MeetingTranscriber.App.Services;

internal static class DeepgramTranscriptionService
{
    private static readonly HttpClient Client = new() { Timeout = DeepgramTranscription.LongEnoughForAWholeMeeting };

    public static SendingToTheProvider Sending() => async (audio, asked, response, stopping) =>
    {
        var key = DeepgramKey.OfThisInstall().Read();

        return await new DeepgramTranscription(Client)
            .SendAsync(audio, asked, key, response, stopping)
            .ConfigureAwait(false);
    };
}
