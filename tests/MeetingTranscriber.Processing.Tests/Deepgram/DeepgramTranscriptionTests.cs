using System.Net;
using System.Security.Cryptography;
using System.Text;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Processing.Deepgram;

namespace MeetingTranscriber.Processing.Tests.Deepgram;

public sealed class DeepgramTranscriptionTests : IDisposable
{
    private const string Key = "not-a-real-key-0123456789";

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public DeepgramTranscriptionTests() => folder.Create();

    public static TheoryData<string> Fixtures => new(DeepgramFixtures.All);

    [Fact]
    public async Task A_two_channel_meeting_goes_up_as_multichannel_and_comes_back_readable()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);

        var (_, bytes) = await CallAsync(fake, SourceProfile.Multichannel);

        var query = fake.Asked!.RequestUri!.Query;
        query.ShouldContain("multichannel=true");
        query.ShouldContain("diarize_model=v2");

        var transcript = DeepgramTranscriptParser.Parse(
            Encoding.UTF8.GetString(bytes), SourceProfile.Multichannel);
        transcript.Channels.Count.ShouldBe(2);
        transcript.Segments.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task A_single_track_file_goes_up_as_diarize_and_comes_back_readable()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.SingleTrackDiarized);

        var (_, bytes) = await CallAsync(fake, SourceProfile.Diarize, OneTrack());

        var query = fake.Asked!.RequestUri!.Query;
        query.ShouldNotContain("multichannel");
        query.ShouldContain("diarize_model=v2");

        var transcript = DeepgramTranscriptParser.Parse(
            Encoding.UTF8.GetString(bytes), SourceProfile.Diarize);
        transcript.Channels.Count.ShouldBe(1);
        transcript.Segments.ShouldNotBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Every_committed_response_comes_back_whole_under_its_own_profile(string fixture)
    {
        var profile = DeepgramFixtures.ProfileOf(fixture);
        using var fake = FakeDeepgram.Answering(fixture);

        var (_, bytes) = await CallAsync(fake, profile);

        var transcript = DeepgramTranscriptParser.Parse(Encoding.UTF8.GetString(bytes), profile);
        transcript.Channels.Count.ShouldBe(profile.ChannelCount());
    }

    [Fact]
    public async Task The_key_travels_in_one_header_and_appears_nowhere_else()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);

        await CallAsync(fake, SourceProfile.Multichannel);

        fake.Asked!.Headers.Authorization!.Scheme.ShouldBe("Token");
        fake.Asked!.Headers.Authorization!.Parameter.ShouldBe(Key);
        fake.Asked!.RequestUri!.ToString().ShouldNotContain(Key);
        fake.Asked!.Headers
            .Where(header => header.Key != "Authorization")
            .SelectMany(header => header.Value)
            .ShouldAllBe(value => !value.Contains(Key));
    }

    [Fact]
    public async Task The_bytes_that_come_back_are_written_exactly_as_they_arrived()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);

        var (_, bytes) = await CallAsync(fake, SourceProfile.Multichannel);

        Sha256Of(bytes).ShouldBe(Sha256Of(
            File.ReadAllBytes(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort))));
    }

    [Fact]
    public async Task What_was_written_is_what_the_call_says_it_wrote()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);

        var (written, bytes) = await CallAsync(fake, SourceProfile.Multichannel);

        written.ShouldBe(
            new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort)).Length);
        written.ShouldBe(bytes.Length);
    }

    [Fact]
    public async Task A_response_this_build_cannot_read_is_still_written_whole()
    {
        using var fake = FakeDeepgram.AnsweringWith(HttpStatusCode.OK, "not json at all");

        var (written, bytes) = await CallAsync(fake, SourceProfile.Multichannel);

        written.ShouldBe(15);
        Encoding.UTF8.GetString(bytes).ShouldBe("not json at all");
    }

    [Fact]
    public async Task A_key_the_provider_will_not_take_says_so_without_repeating_it()
    {
        using var fake = FakeDeepgram.AnsweringWith(
            HttpStatusCode.Unauthorized,
            """{"err_code":"INVALID_AUTH","err_msg":"Token is invalid or expired"}""");

        var refused = await ShouldRefuseAsync(fake, SourceProfile.Multichannel);

        refused.Message.ShouldContain("401");
        refused.Message.ShouldContain("Token is invalid or expired");
        refused.Message.ShouldNotContain(Key);
        refused.WhyNothingWasCharged.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_connection_that_failed_with_nothing_said_about_where_promises_nothing_about_the_charge()
    {
        using var fake = FakeDeepgram.ConnectionFailing();

        var refused = await ShouldRefuseAsync(fake, SourceProfile.Multichannel);

        refused.InnerException.ShouldBeOfType<HttpRequestException>();
        refused.Message.ShouldContain("is not something this end can tell");
        refused.Message.ShouldNotContain("nothing was charged");
        refused.WhyNothingWasCharged.ShouldBeNull();
    }

    [Fact]
    public async Task A_provider_that_was_never_reached_says_nothing_was_charged()
    {
        using var fake = FakeDeepgram.NeverConnecting();

        var refused = await ShouldRefuseAsync(fake, SourceProfile.Multichannel);

        refused.Message.ShouldContain("nothing was sent and nothing was charged");
        refused.WhyNothingWasCharged.ShouldNotBeNull();
        refused.WhyNothingWasCharged.ShouldBe(JobFailure.ProviderNotReached);
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError)]
    [InlineData(HttpRequestError.SecureConnectionError)]
    public async Task Every_kind_of_connection_that_never_opened_says_nothing_was_charged(
        HttpRequestError error)
    {
        using var fake = FakeDeepgram.FailingToConnect(error);

        var refused = await ShouldRefuseAsync(fake, SourceProfile.Multichannel);

        refused.Message.ShouldContain("nothing was sent and nothing was charged");
        refused.WhyNothingWasCharged.ShouldNotBeNull();
        refused.WhyNothingWasCharged.ShouldBe(JobFailure.ProviderNotReached);
    }

    [Fact]
    public async Task A_call_that_ran_out_of_time_promises_nothing_about_the_charge()
    {
        using var fake = FakeDeepgram.NeverAnswering();

        var refused = await ShouldRefuseAsync(
            fake, SourceProfile.Multichannel, timeout: TimeSpan.FromMilliseconds(200));

        refused.Message.ShouldContain("did not answer within the time this call was given");
        refused.Message.ShouldContain("is not something this end can tell");
        refused.WhyNothingWasCharged.ShouldBeNull();
    }

    [Fact]
    public async Task A_call_somebody_cancelled_is_a_cancellation_and_not_a_provider_failure()
    {
        using var fake = FakeDeepgram.NeverAnswering();
        using var cancelling = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Should.ThrowAsync<OperationCanceledException>(
            () => CallAsync(fake, SourceProfile.Multichannel, cancellation: cancelling.Token));
    }

    [Fact]
    public async Task A_failure_on_the_providers_own_side_promises_nothing_about_the_charge()
    {
        using var fake = FakeDeepgram.AnsweringWith(HttpStatusCode.InternalServerError, "");

        var refused = await ShouldRefuseAsync(fake, SourceProfile.Multichannel);

        refused.Message.ShouldContain("500");
        refused.Message.ShouldContain("is not something this end can tell");
        refused.WhyNothingWasCharged.ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, JobFailure.RequestRefused)]
    [InlineData(HttpStatusCode.Unauthorized, JobFailure.KeyRefused)]
    [InlineData(HttpStatusCode.PaymentRequired, JobFailure.OutOfCredit)]
    [InlineData(HttpStatusCode.Forbidden, JobFailure.KeyRefused)]
    [InlineData(HttpStatusCode.TooManyRequests, JobFailure.OverItsRate)]
    [InlineData(HttpStatusCode.InternalServerError, null)]
    [InlineData(HttpStatusCode.ServiceUnavailable, null)]
    public async Task A_refusal_says_whether_it_could_have_been_charged(
        HttpStatusCode status, JobFailure? kind)
    {
        using var fake = FakeDeepgram.AnsweringWith(status, "");

        var refused = await ShouldRefuseAsync(fake, SourceProfile.Multichannel);

        refused.WhyNothingWasCharged.ShouldBe(kind);
        (refused.WhyNothingWasCharged is null).ShouldBe(kind is null);
    }

    [Fact]
    public async Task A_response_that_stopped_partway_is_never_offered_as_a_response()
    {
        using var fake = FakeDeepgram.AnsweringPartOf(DeepgramFixtures.TwoChannelShort, 4096);
        using var written = new MemoryStream();

        var refused = await Should.ThrowAsync<DeepgramCallException>(
            () => SendAsync(fake, SourceProfile.Multichannel, written));

        refused.Message.ShouldContain("did not arrive whole");
        refused.Message.ShouldContain("charged");
        refused.WhyNothingWasCharged.ShouldBeNull();

        refused.InnerException.ShouldBeAssignableTo<IOException>();

        written.ToArray().Length.ShouldBe(4096);
    }

    [Fact]
    public async Task A_destination_that_will_not_take_the_bytes_is_not_blamed_on_the_provider()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);
        using var full = new NoRoom();

        var refused = await Should.ThrowAsync<IOException>(
            () => SendAsync(fake, SourceProfile.Multichannel, full));

        refused.ShouldNotBeOfType<DeepgramCallException>();
        refused.Message.ShouldBe(NoRoom.WhatADiskSays);
    }

    [Fact]
    public async Task A_body_that_goes_quiet_ends_when_the_caller_says_so()
    {
        using var fake = FakeDeepgram.AnsweringAndGoingQuiet(DeepgramFixtures.TwoChannelShort, 4096);
        using var written = new MemoryStream();
        using var giveUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var stopped = await Should.ThrowAsync<OperationCanceledException>(
            () => SendAsync(fake, SourceProfile.Multichannel, written, giveUp.Token));

        written.ToArray().Length.ShouldBe(4096);
    }

    [Fact]
    public async Task A_file_that_is_not_there_is_answered_before_the_call_is_made()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);
        var missing = new FileInfo(Path.Combine(folder.FullName, "no-such-meeting.wav"));

        var lost = await Should.ThrowAsync<FileNotFoundException>(
            () => CallAsync(fake, SourceProfile.Multichannel, missing));

        lost.FileName.ShouldBe(missing.FullName);
        fake.Asked.ShouldBeNull();
    }

    [Fact]
    public async Task The_audio_goes_up_as_flac_holding_exactly_what_was_recorded()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.TwoChannelShort);
        var audio = BothChannels();

        await CallAsync(fake, SourceProfile.Multichannel, audio);

        fake.Asked!.Method.ShouldBe(HttpMethod.Post);
        fake.Asked!.Content!.Headers.ContentType!.MediaType.ShouldBe("audio/flac");
        var sent = FlacReader.Read(fake.Sent);
        sent.Channels.Length.ShouldBe(2);
        sent.Channels[0].ShouldAllBe(sample => sample == (short)(0.5f * short.MaxValue));
        sent.Channels[1].ShouldAllBe(sample => sample == (short)(0.25f * short.MaxValue));
        sent.Channels[0].Length.ShouldBe(480);
    }

    [Fact]
    public async Task A_wav_the_encoder_does_not_take_goes_up_as_itself()
    {
        using var fake = FakeDeepgram.Answering(DeepgramFixtures.SingleTrackDiarized);
        var audio = ForeignWav.Wide(
            new FileInfo(Path.Combine(folder.FullName, $"{Guid.NewGuid():n}.wav")), rate: 48_000, channels: 1, frames: 480);

        await CallAsync(fake, SourceProfile.Diarize, audio);

        fake.Asked!.Content!.Headers.ContentType!.MediaType.ShouldBe("audio/wav");
        fake.Sent.ShouldBe(File.ReadAllBytes(audio.FullName));
    }

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Sha256Of(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private async Task<(long Written, byte[] Bytes)> CallAsync(
        FakeDeepgram fake,
        SourceProfile profile,
        FileInfo? audio = null,
        TimeSpan? timeout = null,
        CancellationToken? cancellation = null)
    {
        using var written = new MemoryStream();

        var count = await SendAsync(fake, profile, written, cancellation, audio, timeout);

        return (count, written.ToArray());
    }

    private async Task<long> SendAsync(
        FakeDeepgram fake,
        SourceProfile profile,
        Stream into,
        CancellationToken? cancellation = null,
        FileInfo? audio = null,
        TimeSpan? timeout = null)
    {
        using var client = fake.Client(timeout);

        return await new DeepgramTranscription(client).SendAsync(
            audio ?? BothChannels(),
            new DeepgramRequest(profile, "es"),
            Key,
            into,
            cancellation ?? TestContext.Current.CancellationToken);
    }

    private async Task<DeepgramCallException> ShouldRefuseAsync(
        FakeDeepgram fake, SourceProfile profile, TimeSpan? timeout = null) =>
        await Should.ThrowAsync<DeepgramCallException>(() => CallAsync(fake, profile, timeout: timeout));

    private FileInfo BothChannels() => Wav(0.5f, 0.25f);

    private FileInfo OneTrack() => Wav(0.5f);

    private FileInfo Wav(params float[] levels) => ForeignWav.Steady(
        new FileInfo(Path.Combine(folder.FullName, $"{Guid.NewGuid():n}.wav")),
        rate: 48_000,
        frames: 480,
        levels);

    private sealed class NoRoom : Stream
    {
        internal const string WhatADiskSays = "There is not enough space on the disk.";

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new IOException(WhatADiskSays);
    }
}
