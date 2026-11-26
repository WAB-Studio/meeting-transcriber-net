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
    public void The_same_ask_is_the_same_value()
    {
        new DeepgramRequest(SourceProfile.Multichannel, "es")
            .ShouldBe(new DeepgramRequest(SourceProfile.Multichannel, "es"));

        new DeepgramRequest(SourceProfile.Multichannel, "es")
            .ShouldNotBe(new DeepgramRequest(SourceProfile.Diarize, "es"));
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
    public void The_options_are_the_query_of_the_url_it_is_sent_to()
    {
        new DeepgramRequest(SourceProfile.Diarize, "es").At().ToString().ShouldBe(
            "https://api.deepgram.com/v1/listen?"
            + new DeepgramRequest(SourceProfile.Diarize, "es").Options);
    }

    [Fact]
    public void A_language_with_nothing_in_it_is_not_a_language()
    {
        Should.Throw<ArgumentException>(() => new DeepgramRequest(SourceProfile.Diarize, "  "));
        new DeepgramRequest(SourceProfile.Diarize, " es ").Language.ShouldBe("es");
    }

    [Fact]
    public void No_profile_asks_for_the_deprecated_diarizer()
    {
        foreach (var profile in Enum.GetValues<SourceProfile>())
        {
            var options = new DeepgramRequest(profile, "es").Options.Split('&');

            options.ShouldNotContain(option => option.StartsWith("diarize=", StringComparison.Ordinal));
            options.ShouldContain($"diarize_model={DeepgramRequest.Diarizer}");
        }
    }

    [Fact]
    public void A_profile_the_domain_does_not_have_is_not_asked_for()
    {
        Should.Throw<AudioContractException>(() => new DeepgramRequest((SourceProfile)99, "es"));
    }
}
