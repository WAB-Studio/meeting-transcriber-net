using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;

namespace MeetingTranscriber.App.Services;

public sealed class DeepgramTranscriptionService(DeepgramKey key)
{
    private readonly HttpClient _client = new() { Timeout = DeepgramTranscription.LongEnoughForAWholeMeeting };

    public SendingToTheProvider Sending() => async (audio, asked, response, stopping) =>
        await new DeepgramTranscription(_client).SendAsync(audio, asked, key.Read(), response, stopping).ConfigureAwait(false);
}
