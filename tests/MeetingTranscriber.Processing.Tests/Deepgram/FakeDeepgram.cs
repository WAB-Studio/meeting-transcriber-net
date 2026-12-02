using System.Diagnostics;
using System.Net;

namespace MeetingTranscriber.Processing.Tests.Deepgram;

internal sealed class FakeDeepgram : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer;

    private FakeDeepgram(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) =>
        this.answer = answer;

    internal HttpRequestMessage? Asked { get; private set; }

    internal byte[] Sent { get; private set; } = [];

    internal static FakeDeepgram Answering(string fixture) => Serving(
        () => new Arriving(File.OpenRead(DeepgramFixtures.PathOf(fixture)), HowItEnds.Whole, () => { }));

    internal static FakeDeepgram AnsweringPartOf(string fixture, int bytes) => Serving(
        () => new Arriving(new MemoryStream(FirstOf(fixture, bytes)), HowItEnds.Truncated, () => { }));

    internal static FakeDeepgram AnsweringAndGoingQuiet(string fixture, int bytes, Action wentQuiet) => Serving(
        () => new Arriving(new MemoryStream(FirstOf(fixture, bytes)), HowItEnds.Quiet, wentQuiet));

    internal static FakeDeepgram AnsweringWith(HttpStatusCode status, string body) => new(
        (_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) }));

    internal static FakeDeepgram ConnectionFailing() => new(
        (_, _) => throw new HttpRequestException("The connection failed."));

    internal static FakeDeepgram NeverConnecting() => new(
        (_, _) => throw new HttpRequestException(
            HttpRequestError.NameResolutionError, "No such host is known."));

    internal static FakeDeepgram FailingToConnect(HttpRequestError error) => new(
        (_, _) => throw new HttpRequestException(error, "The connection never opened."));

    internal static FakeDeepgram NeverAnswering() => new(
        async (_, waiting) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, waiting);
            throw new UnreachableException();
        });

    internal HttpClient Client(TimeSpan? timeout = null) =>
        new(this) { Timeout = timeout ?? TimeSpan.FromMinutes(1) };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Asked = request;
        Sent = request.Content is null
            ? []
            : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        return await answer(request, cancellationToken);
    }

    private static FakeDeepgram Serving(Func<Stream> body) => new(
        (_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body()) }));

    private static byte[] FirstOf(string fixture, int bytes)
    {
        using var file = File.OpenRead(DeepgramFixtures.PathOf(fixture));
        var first = new byte[bytes];
        file.ReadExactly(first);
        return first;
    }

    private enum HowItEnds
    {
        Whole,

        Truncated,

        Quiet,
    }

    private sealed class Arriving(Stream behind, HowItEnds ends, Action wentQuiet) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = behind.Read(buffer, offset, count);

            return read > 0 ? read : Ended();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await behind.ReadAsync(buffer, cancellationToken);
            if (read > 0)
            {
                return read;
            }

            if (ends is not HowItEnds.Quiet)
            {
                return Ended();
            }

            wentQuiet();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new UnreachableException();
        }

        private int Ended() => ends switch
        {
            HowItEnds.Whole => 0,
            HowItEnds.Truncated =>
                throw new IOException("The connection was closed before the response ended."),
            _ => throw new NotSupportedException(
                "A body that goes quiet has to be read asynchronously to be waited on."),
        };

        public override void Flush() => behind.Flush();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                behind.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
