using System.Security.Cryptography;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Processing.Deepgram;

namespace MeetingTranscriber.Processing.Tests.Deepgram;

public class FixtureParsingTests
{
    public static TheoryData<string> Fixtures => new(DeepgramFixtures.All);

    public static TheoryData<string> Multichannel =>
        new(DeepgramFixtures.WithProfile(SourceProfile.Multichannel));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void A_real_response_becomes_speech_the_domain_can_group(string name)
    {
        var turns = Turns.Group(Parse(name).Segments);

        turns.ShouldNotBeEmpty();
        turns.Select(turn => turn.Ordinal).ShouldBe(Enumerable.Range(0, turns.Count));
        turns.Select(turn => turn.Start).ShouldBeInOrder();
        turns.ShouldAllBe(turn => turn.End >= turn.Start);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Every_speaker_of_a_meeting_gets_a_label_of_their_own(string name)
    {
        var transcript = Parse(name);

        var labels = transcript.Channels.SelectMany(channel => channel.SpeakerLabels).ToArray();
        labels.ShouldBeUnique();
        transcript.Segments
            .Where(segment => !string.IsNullOrWhiteSpace(segment.Text))
            .Select(segment => segment.SpeakerLabel)
            .Distinct()
            .ShouldBe(labels, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void What_the_response_says_about_its_own_length_is_read(string name)
    {
        var transcript = Parse(name);

        transcript.Audio.ShouldBeGreaterThanOrEqualTo(transcript.Segments.Max(segment => segment.End));
    }

    [Theory]
    [MemberData(nameof(Multichannel))]
    public void A_captured_meeting_comes_back_as_the_two_channels_it_was_sent_as(string name)
    {
        var transcript = Parse(name);

        transcript.Channels.Select(channel => channel.Channel)
            .ShouldBe([AudioChannel.Loopback, AudioChannel.Microphone]);
        transcript.Channels.Select(channel => channel.Index)
            .ShouldBe([CapturedAudio.IndexOf(AudioChannel.Loopback), CapturedAudio.IndexOf(AudioChannel.Microphone)]);
    }

    [Fact]
    public void A_microphone_that_caught_nothing_is_a_silent_channel_and_not_a_missing_one()
    {
        var transcript = Parse(DeepgramFixtures.TwoChannelSilentMe);

        transcript.Channels.Count.ShouldBe(2);
        transcript.SilentChannels.Select(channel => channel.Channel).ShouldBe([AudioChannel.Microphone]);
        transcript.Segments.ShouldNotBeEmpty();
        transcript.Segments.ShouldAllBe(segment => segment.Channel == AudioChannel.Loopback);
    }

    [Fact]
    public void Two_people_sharing_the_microphone_come_back_as_two_speakers()
    {
        var microphone = Parse(DeepgramFixtures.TwoChannelLong)
            .Channels[CapturedAudio.IndexOf(AudioChannel.Microphone)];

        microphone.SpeakerLabels.ShouldBe(["ch1:speaker_0", "ch1:speaker_1"]);
    }

    [Fact]
    public void A_single_track_keeps_its_speakers_apart_without_a_channel_to_help()
    {
        var transcript = Parse(DeepgramFixtures.SingleTrackDiarized);

        transcript.Channels.ShouldHaveSingleItem().Channel.ShouldBeNull();
        transcript.Segments.ShouldAllBe(segment => segment.Channel == null);
        transcript.Channels[0].SpeakerLabels.ShouldBe(
            ["speaker_0", "speaker_1", "speaker_2", "speaker_3", "speaker_4", "speaker_5"]);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Reading_the_same_response_twice_reads_the_same_thing(string name)
    {
        Parse(name).Segments.ShouldBe(Parse(name).Segments);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Reading_a_response_does_not_touch_the_file(string name)
    {
        var copy = new FileInfo(Path.Combine(
            Path.GetTempPath(), $"{nameof(FixtureParsingTests)}-{Guid.NewGuid():N}.json"));
        try
        {
            File.Copy(DeepgramFixtures.PathOf(name), copy.FullName);
            copy.IsReadOnly = true;
            var before = Sha256(copy.FullName);

            DeepgramTranscriptParser.ParseFile(copy.FullName, DeepgramFixtures.ProfileOf(name))
                .Segments.ShouldNotBeEmpty();

            Sha256(copy.FullName).ShouldBe(before);
        }
        finally
        {
            copy.Refresh();
            if (copy.Exists)
            {
                copy.IsReadOnly = false;
                copy.Delete();
            }
        }
    }

    private static DeepgramTranscript Parse(string name) =>
        DeepgramTranscriptParser.ParseFile(DeepgramFixtures.PathOf(name), DeepgramFixtures.ProfileOf(name));

    private static string Sha256(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }
}
