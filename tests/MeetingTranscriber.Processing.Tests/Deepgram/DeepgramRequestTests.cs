using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Processing.Deepgram;

namespace MeetingTranscriber.Processing.Tests.Deepgram;

public class DeepgramRequestTests
{
    [Fact]
    public void Each_profile_spells_the_whole_of_what_it_asks_for()
    {
        new DeepgramRequest(SourceProfile.Multichannel, "es").Options.ShouldBe(
            "model=nova-3&language=es&smart_format=true&utterances=true&diarize_model=v2&multichannel=true");

        new DeepgramRequest(SourceProfile.Diarize, "es").Options.ShouldBe(
            "model=nova-3&language=es&smart_format=true&utterances=true&diarize_model=v2");
    }

    [Fact]
    public void Two_requests_asking_the_same_thing_hash_the_same_and_two_asking_differently_do_not()
    {
        new DeepgramRequest(SourceProfile.Multichannel, "es").BillableConfigHash.ShouldBe(
            new DeepgramRequest(SourceProfile.Multichannel, "es").BillableConfigHash);

        new DeepgramRequest(SourceProfile.Multichannel, "es").BillableConfigHash.ShouldNotBe(
            new DeepgramRequest(SourceProfile.Diarize, "es").BillableConfigHash);
    }

    [Fact]
    public void A_language_with_nothing_in_it_is_not_a_language()
    {
        new DeepgramRequest(SourceProfile.Diarize, " es ").Language.ShouldBe("es");
    }

}
