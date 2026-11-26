using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Tests.Knowledge;

public class SpeakersTests
{
    [Fact]
    public void One_speaker_on_the_microphone_is_the_user_and_nothing_is_asked()
    {
        var resolution = Speakers.Resolve(
            SourceProfile.Multichannel,
            [Said(AudioChannel.Microphone, 0), Said(AudioChannel.Loopback, 0)]);

        resolution.Mine.ShouldBe("ch1:speaker_0");
        resolution.NeedingAPerson.ShouldBe(["ch0:speaker_0"]);
    }

    [Fact]
    public void Two_speakers_on_the_microphone_settle_nobody_and_both_wait_for_a_person()
    {
        var resolution = Speakers.Resolve(
            SourceProfile.Multichannel,
            [Said(AudioChannel.Microphone, 0), Said(AudioChannel.Microphone, 1), Said(AudioChannel.Loopback, 0)]);

        resolution.Mine.ShouldBeNull();
        resolution.NeedsAPerson.ShouldBeTrue();
        resolution.NeedingAPerson.ShouldBe(["ch0:speaker_0", "ch1:speaker_0", "ch1:speaker_1"]);
    }

    [Fact]
    public void A_microphone_nobody_spoke_into_settles_nobody_and_asks_nothing_about_it()
    {
        var resolution = Speakers.Resolve(SourceProfile.Multichannel, [Said(AudioChannel.Loopback, 0)]);

        resolution.Mine.ShouldBeNull();
        resolution.NeedingAPerson.ShouldBe(["ch0:speaker_0"]);
    }

    [Fact]
    public void A_single_track_settles_nobody_even_when_only_one_person_speaks()
    {
        var resolution = Speakers.Resolve(SourceProfile.Diarize, [Said(null, 0)]);

        resolution.Mine.ShouldBeNull();
        resolution.NeedingAPerson.ShouldBe(["speaker_0"]);
    }

    [Fact]
    public void A_speaker_who_said_nothing_is_not_somebody_to_resolve()
    {
        var resolution = Speakers.Resolve(
            SourceProfile.Multichannel,
            [Said(AudioChannel.Microphone, 0), Said(AudioChannel.Microphone, 1, "   ")]);

        resolution.Mine.ShouldBe("ch1:speaker_0");
        resolution.NeedingAPerson.ShouldBeEmpty();
    }

    [Fact]
    public void The_same_speaker_heard_all_meeting_is_still_one_speaker()
    {
        var resolution = Speakers.Resolve(
            SourceProfile.Multichannel,
            [Said(AudioChannel.Microphone, 0), Said(AudioChannel.Microphone, 0), Said(AudioChannel.Microphone, 0)]);

        resolution.Mine.ShouldBe("ch1:speaker_0");
        resolution.NeedingAPerson.ShouldBeEmpty();
    }

    [Fact]
    public void A_profile_the_domain_does_not_have_reaches_no_answer()
    {
        const SourceProfile unknown = (SourceProfile)99;

        Should.Throw<AudioContractException>(() => Speakers.Resolve(unknown, [Said(null, 0)]));
    }

    private static SpeechSegment Said(AudioChannel? channel, int speaker, string text = "Lento.") => new(
        Duration.Zero,
        Duration.FromMilliseconds(1_000),
        channel,
        SpeakerLabels.For(channel, speaker),
        text);
}
