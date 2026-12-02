using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Processing.Deepgram;

namespace MeetingTranscriber.Processing.Tests.Deepgram;

public sealed class LiveInvariantsTests
{
    public static TheoryData<string> Fixtures => new(DeepgramFixtures.All);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Every_committed_response_holds_every_invariant(string fixture)
    {
        var read = Read(fixture);

        var verdict = LiveInvariants.Of(read, Sent(fixture, read));

        verdict.Broken.ShouldBeEmpty();
        verdict.Held.ShouldBeTrue();
        verdict.Turns.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void A_response_whose_length_is_not_the_audio_s_is_named()
    {
        var read = Read(DeepgramFixtures.TwoChannelShort);
        var sent = Sent(DeepgramFixtures.TwoChannelShort, read) with
        {
            Length = read.Audio + Duration.FromSeconds(120),
        };

        var verdict = LiveInvariants.Of(read, sent);

        verdict.Held.ShouldBeFalse();
        verdict.Broken.Count.ShouldBe(1);
        verdict.Broken[0].ShouldContain($"{read.Audio}");
        verdict.Broken[0].ShouldContain($"{sent.Length}");
        verdict.Broken[0].ShouldContain(sent.File.Name);
    }

    [Fact]
    public void A_length_a_second_out_is_not_a_failure()
    {
        var read = Read(DeepgramFixtures.TwoChannelShort);
        var sent = Sent(DeepgramFixtures.TwoChannelShort, read) with
        {
            Length = read.Audio + Duration.FromMilliseconds(900),
        };

        LiveInvariants.Of(read, sent).Held.ShouldBeTrue();
    }

    [Fact]
    public void An_utterance_after_the_end_of_the_audio_is_named()
    {
        var read = Read(DeepgramFixtures.TwoChannelShort);
        var beyond = read with
        {
            Segments =
            [
                .. read.Segments,
                new SpeechSegment(
                    read.Audio + Duration.FromSeconds(30),
                    read.Audio + Duration.FromSeconds(35),
                    AudioChannel.Loopback,
                    "ch0:speaker_0",
                    "coati"),
            ],
        };

        var verdict = LiveInvariants.Of(beyond, Sent(DeepgramFixtures.TwoChannelShort, read));

        verdict.Held.ShouldBeFalse();
        verdict.Broken.Count.ShouldBe(1);
        verdict.Broken[0].ShouldContain("1 utterance(s)");
        verdict.Broken[0].ShouldContain($"{read.Audio}");
    }

    [Fact]
    public void A_response_nobody_was_heard_in_is_a_failure()
    {
        var read = Read(DeepgramFixtures.TwoChannelShort);

        var verdict = LiveInvariants.Of(
            read with { Segments = [] }, Sent(DeepgramFixtures.TwoChannelShort, read));

        verdict.Turns.ShouldBe(0);
        verdict.Held.ShouldBeFalse();
        verdict.Broken.Count.ShouldBe(1);
        verdict.Broken[0].ShouldContain("nothing was heard");
        verdict.Broken[0].ShouldContain("language");
    }

    [Fact]
    public void A_silent_channel_is_said_and_is_not_a_failure()
    {
        var read = Read(DeepgramFixtures.TwoChannelSilentMe);

        var verdict = LiveInvariants.Of(read, Sent(DeepgramFixtures.TwoChannelSilentMe, read));

        verdict.Held.ShouldBeTrue();
        verdict.Broken.ShouldBeEmpty();
        verdict.WorthSaying.Count.ShouldBe(1);
        verdict.WorthSaying[0].ShouldContain("channel 1");
        verdict.WorthSaying[0].ShouldContain("the microphone");
    }

    [Fact]
    public void Nothing_here_reads_a_word_of_what_was_said()
    {
        var read = Read(DeepgramFixtures.TwoChannelLong);
        var sent = Sent(DeepgramFixtures.TwoChannelLong, read);
        var reworded = read with
        {
            Segments = [.. read.Segments.Select(segment => segment with { Text = "coati" })],
        };

        var said = LiveInvariants.Of(read, sent);
        var otherwise = LiveInvariants.Of(reworded, sent);

        otherwise.Turns.ShouldBe(said.Turns);
        otherwise.Broken.ShouldBe(said.Broken);
        otherwise.WorthSaying.ShouldBe(said.WorthSaying);
    }

    private static DeepgramTranscript Read(string fixture) => DeepgramTranscriptParser.ParseFile(
        DeepgramFixtures.PathOf(fixture), DeepgramFixtures.ProfileOf(fixture));

    private static LiveAudio Sent(string fixture, DeepgramTranscript read) => new(
        new FileInfo(fixture + ".wav"), DeepgramFixtures.ProfileOf(fixture), read.Audio);
}
