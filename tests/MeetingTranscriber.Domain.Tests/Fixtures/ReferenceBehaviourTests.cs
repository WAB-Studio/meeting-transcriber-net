using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Domain.Tests.Fixtures;

public class ReferenceBehaviourTests
{
    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void A_real_meeting_becomes_turns_a_citation_can_land_on(string name)
    {
        var turns = Turns.Group(FixtureResponses.Segments(name));

        turns.ShouldNotBeEmpty();
        turns.Select(turn => turn.Ordinal).ShouldBe(Enumerable.Range(0, turns.Count));
        turns.ShouldAllBe(turn => turn.Text.Trim().Length > 0);
        turns.ShouldAllBe(turn => turn.End >= turn.Start);
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void Turns_run_forwards(string name)
    {
        var turns = Turns.Group(FixtureResponses.Segments(name));

        turns.Select(turn => turn.Start).ShouldBeInOrder();
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void Grouping_says_less_than_the_provider_did_and_loses_nothing(string name)
    {
        var segments = FixtureResponses.Segments(name);
        var turns = Turns.Group(segments);

        turns.Count.ShouldBeLessThan(segments.Count);
        Words(turns.Select(turn => turn.Text)).ShouldBe(Words(segments.Select(segment => segment.Text)));
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.EachWithBothSidesHeard), MemberType = typeof(FixtureTheories))]
    public void Both_sides_of_a_call_get_their_own_turns(string name)
    {
        var turns = Turns.Group(FixtureResponses.Segments(name));

        turns.Select(turn => turn.Channel).Distinct().ShouldBe(
            [AudioChannel.Loopback, AudioChannel.Microphone],
            ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void Nothing_that_could_have_been_one_turn_was_left_as_two(string name)
    {
        var turns = Turns.Group(FixtureResponses.Segments(name));

        turns.Zip(turns.Skip(1))
            .ShouldAllBe(pair => pair.First.Channel != pair.Second.Channel
                || pair.First.SpeakerLabel != pair.Second.SpeakerLabel
                || pair.Second.Start > pair.First.End + Turns.MaxSilence);
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void No_turn_swallows_the_meeting_it_belongs_to(string name)
    {
        var turns = Turns.Group(FixtureResponses.Segments(name));
        var meeting = turns[^1].End - turns[0].Start;

        turns.Count.ShouldBeGreaterThan(1);
        turns.ShouldAllBe(turn => (turn.End - turn.Start).Milliseconds * 2 < meeting.Milliseconds);
    }

    [Fact]
    public void A_channel_nobody_spoke_on_contributes_no_turns()
    {
        var turns = Turns.Group(FixtureResponses.Segments(DeepgramFixtures.TwoChannelSilentMe));

        turns.ShouldAllBe(turn => turn.Channel == AudioChannel.Loopback);
    }

    [Fact]
    public void A_single_track_keeps_its_speakers_apart_without_a_channel_to_help()
    {
        var turns = Turns.Group(FixtureResponses.Segments(DeepgramFixtures.SingleTrackDiarized));

        turns.ShouldAllBe(turn => turn.Channel == null);
        turns.Select(turn => turn.SpeakerLabel).Distinct().Count().ShouldBeGreaterThan(1);
    }

    [Fact]
    public void Sorting_is_still_the_reason_a_transcript_reads_as_a_conversation()
    {
        var segments = FixtureResponses.Segments(DeepgramFixtures.TwoChannelShort);
        var shuffled = segments.OrderBy(segment => segment.Channel).ThenBy(segment => segment.Start);

        Turns.Group(shuffled).ShouldBe(Turns.Group(segments));
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void Only_a_microphone_that_caught_one_speaker_settles_who_it_was(string name)
    {
        var segments = FixtureResponses.Segments(name);
        var microphone = DeepgramFixtures.ProfileOf(name).MicrophoneChannel();

        var resolution = Speakers.Resolve(DeepgramFixtures.ProfileOf(name), segments);
        var onMicrophone = segments
            .Where(segment => segment.Channel == microphone && microphone is not null)
            .Select(segment => segment.SpeakerLabel)
            .Distinct()
            .ToArray();

        (resolution.Mine is not null).ShouldBe(onMicrophone.Length == 1);
        segments.Select(segment => segment.SpeakerLabel).Distinct()
            .ShouldBe([.. resolution.NeedingAPerson, .. resolution.Mine is null ? Array.Empty<string>() : [resolution.Mine]], ignoreOrder: true);
    }

    [Fact]
    public void Two_people_at_one_microphone_is_a_meeting_that_actually_happened()
    {
        var resolution = Speakers.Resolve(
            SourceProfile.Multichannel,
            FixtureResponses.Segments(DeepgramFixtures.TwoChannelLong));

        resolution.Mine.ShouldBeNull();
        resolution.NeedingAPerson.ShouldContain("ch1:speaker_0");
        resolution.NeedingAPerson.ShouldContain("ch1:speaker_1");
    }

    [Fact]
    public void One_voice_on_the_microphone_settles_the_user_and_leaves_the_meeting_to_a_person()
    {
        var resolution = Speakers.Resolve(
            SourceProfile.Multichannel,
            FixtureResponses.Segments(DeepgramFixtures.TwoChannelOneVoiceMe));

        resolution.Mine.ShouldBe("ch1:speaker_0");

        resolution.NeedingAPerson.ShouldBe(["ch0:speaker_0", "ch0:speaker_1", "ch0:speaker_2"]);
    }

    private static int Words(IEnumerable<string> texts) =>
        texts.Sum(text => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
}
