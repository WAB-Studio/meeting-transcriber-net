using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using MeetingTranscriber.Domain.Jobs;

namespace MeetingTranscriber.Processing.Deepgram;

public sealed class DeepgramTranscription
{
    private const int ChunkBytes = 81_920;

    private const int MostOfARefusalWorthQuoting = 400;

    public static readonly TimeSpan LongEnoughForAWholeMeeting = TimeSpan.FromMinutes(30);

    private readonly HttpClient http;

    public DeepgramTranscription(HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(http);

        this.http = http;
    }

    public async Task<long> SendAsync(
        FileInfo audio,
        DeepgramRequest request,
        string key,
        Stream response,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(response);

        await using var wav = audio.OpenRead();
        var (content, mediaType) = Encoded(wav, cancellation);
        await using var flac = content == wav ? null : content;

        using var message = new HttpRequestMessage(HttpMethod.Post, request.At())
        {
            Content = new StreamContent(content)
            {
                Headers = { ContentType = new MediaTypeHeaderValue(mediaType) },
            },
        };

        message.Headers.Authorization = new AuthenticationHeaderValue("Token", key);

        HttpResponseMessage answered;
        try
        {
            answered = await http
                .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellation)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException noAnswer)
        {
            if (noAnswer.HttpRequestError is HttpRequestError.NameResolutionError
                or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError)
            {
                throw new DeepgramCallException(
                    "Deepgram could not be reached: no connection to it was ever made, so nothing "
                    + $"was sent and nothing was charged: {noAnswer.Message}",
                    JobFailure.ProviderNotReached,
                    noAnswer);
            }

            throw new DeepgramCallException(
                "Deepgram could not be reached, or the connection did not survive the call. "
                + "Whether it charged for the request is not something this end can tell, so "
                + $"nothing is sent again on its own: {noAnswer.Message}",
                whyNothingWasCharged: null,
                noAnswer);
        }
        catch (OperationCanceledException ranOut) when (ranOut.InnerException is TimeoutException)
        {
            throw new DeepgramCallException(
                "Deepgram did not answer within the time this call was given. Whether it charged "
                + "for the request is not something this end can tell, so nothing is sent again on "
                + "its own.",
                whyNothingWasCharged: null,
                ranOut);
        }

        using (answered)
        {
            if (!answered.IsSuccessStatusCode)
            {
                throw await RefusedAsync(answered, cancellation).ConfigureAwait(false);
            }

            await using var body = await answered.Content
                .ReadAsStreamAsync(cancellation)
                .ConfigureAwait(false);

            var written = await CopyAsync(body, response, cancellation).ConfigureAwait(false);
            await response.FlushAsync(cancellation).ConfigureAwait(false);
            return written;
        }
    }

    private static (Stream Content, string MediaType) Encoded(
        FileStream wav, CancellationToken cancellation)
    {
        FileStream? flac = null;
        try
        {
            flac = Scratch();
            if (FlacEncoder.TryEncode(wav, flac, cancellation))
            {
                flac.Position = 0;
                return (flac, FlacEncoder.MediaType);
            }

            flac.Dispose();
            wav.Position = 0;
            return (wav, "audio/wav");
        }
        catch (Exception failed) when (failed is not OperationCanceledException)
        {
            flac?.Dispose();
            throw new DeepgramCallException(
                "The meeting's audio could not be prepared for sending, so nothing was sent and "
                + $"nothing was charged: {failed.Message}",
                JobFailure.CorpusRefused,
                failed);
        }
        catch
        {
            flac?.Dispose();
            throw;
        }
    }

    private static FileStream Scratch() => new(
        Path.Combine(Path.GetTempPath(), $"meeting-transcriber-{Guid.NewGuid():N}.flac"),
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        bufferSize: 1 << 16,
        FileOptions.DeleteOnClose);

    private static async Task<long> CopyAsync(Stream from, Stream to, CancellationToken cancellation)
    {
        var chunk = new byte[ChunkBytes];
        long written = 0;

        while (true)
        {
            int read;
            try
            {
                read = await from.ReadAsync(chunk, cancellation).ConfigureAwait(false);
            }
            catch (Exception cutOff) when (EndedTheBody(cutOff))
            {
                throw new DeepgramCallException(
                    "Deepgram answered and the response did not arrive whole. It transcribed the "
                    + "audio and it charged for it, and what reached this call is a fragment: it "
                    + "is not a response and must not be filed as one.",
                    whyNothingWasCharged: null,
                    cutOff);
            }

            if (read == 0)
            {
                return written;
            }

            await to.WriteAsync(chunk.AsMemory(0, read), cancellation).ConfigureAwait(false);
            written += read;
        }
    }

    private static bool EndedTheBody(Exception cutOff) => cutOff is HttpRequestException or IOException;

    private static async Task<DeepgramCallException> RefusedAsync(
        HttpResponseMessage answered, CancellationToken cancellation)
    {
        var said = await Said(answered, cancellation).ConfigureAwait(false);
        var status = (int)answered.StatusCode;

        var (what, kind) = answered.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => (
                "Deepgram would not accept this machine's key. Nothing was transcribed and nothing "
                + "was charged. Nothing about the key is quoted here on purpose.",
                JobFailure.KeyRefused),
            HttpStatusCode.PaymentRequired => (
                "Deepgram would not take this request: the account behind this key is out of "
                + "credit. Nothing was transcribed.",
                JobFailure.OutOfCredit),
            HttpStatusCode.TooManyRequests => (
                "Deepgram would not take this request yet: the account behind this key is over "
                + "its rate. Nothing was transcribed.",
                JobFailure.OverItsRate),
            _ when status >= 500 => (
                "Deepgram failed the request on its own side. Whether it charged for it is not "
                + "something this end can tell, so nothing is sent again on its own.",
                (JobFailure?)null),
            _ => (
                "Deepgram refused the request. Nothing was transcribed.",
                JobFailure.RequestRefused),
        };

        return new DeepgramCallException(
            said is null ? $"{what} ({status})" : $"{what} ({status}: {said})",
            whyNothingWasCharged: kind);
    }

    private static async Task<string?> Said(HttpResponseMessage answered, CancellationToken cancellation)
    {
        string body;
        try
        {
            body = await answered.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        }
        catch (Exception unreadable) when (EndedTheBody(unreadable))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return Shortened(
                document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("err_msg", out var said)
                && said.ValueKind == JsonValueKind.String
                    ? said.GetString()
                    : body);
        }
        catch (JsonException)
        {
            return Shortened(body);
        }
    }

    private static string? Shortened(string? said)
    {
        var trimmed = said?.Trim();

        return trimmed is null || trimmed.Length <= MostOfARefusalWorthQuoting
            ? trimmed
            : trimmed[..MostOfARefusalWorthQuoting] + "…";
    }
}
