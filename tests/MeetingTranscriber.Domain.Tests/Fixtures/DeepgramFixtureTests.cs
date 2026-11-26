using System.Text.Json;
using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Tests.Fixtures;

public partial class DeepgramFixtureTests
{
    private const string ModelInfo = "metadata.model_info";

    private const string Uuid = "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$";

    [Fact]
    public void The_inventory_names_exactly_the_responses_that_are_committed()
    {
        var committed = DeepgramFixtures.Directory
            .EnumerateFiles("*.json")
            .Select(file => Path.GetFileNameWithoutExtension(file.Name));

        DeepgramFixtures.All.ShouldBe(committed, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void A_fixture_has_the_channels_its_profile_promises(string name)
    {
        using var response = FixtureResponses.Read(name);
        var profile = DeepgramFixtures.ProfileOf(name);
        var channels = response.RootElement.GetProperty("results").GetProperty("channels");

        Should.NotThrow(() => profile.EnsureChannelCount(channels.GetArrayLength()));
        response.RootElement.GetProperty("metadata").GetProperty("channels").GetInt32()
            .ShouldBe(profile.ChannelCount());
    }

    [Fact]
    public void The_long_fixture_is_a_long_meeting()
    {
        using var response = FixtureResponses.Read(DeepgramFixtures.TwoChannelLong);

        Seconds(response).ShouldBeGreaterThan(45 * 60);
    }

    [Fact]
    public void The_diarized_fixture_has_speakers_to_tell_apart()
    {
        using var response = FixtureResponses.Read(DeepgramFixtures.SingleTrackDiarized);

        Turns(response).Select(turn => turn.GetProperty("speaker").GetInt32()).Distinct()
            .Count().ShouldBeGreaterThan(1);
    }

    [Fact]
    public void The_one_voice_fixture_has_one_person_at_the_microphone_and_a_room_on_the_other_side()
    {
        using var response = FixtureResponses.Read(DeepgramFixtures.TwoChannelOneVoiceMe);

        Speakers(response, AudioChannel.Microphone).ShouldBe([0]);
        Speakers(response, AudioChannel.Loopback).Length.ShouldBeGreaterThan(1);
    }

    [Fact]
    public void The_silent_fixture_has_a_channel_nobody_spoke_on()
    {
        using var response = FixtureResponses.Read(DeepgramFixtures.TwoChannelSilentMe);
        var channels = response.RootElement.GetProperty("results").GetProperty("channels");

        var me = Alternative(channels[CapturedAudio.IndexOf(AudioChannel.Microphone)]);
        me.GetProperty("words").GetArrayLength().ShouldBe(0);
        me.GetProperty("transcript").GetString().ShouldBeEmpty();

        Alternative(channels[CapturedAudio.IndexOf(AudioChannel.Loopback)])
            .GetProperty("words").GetArrayLength().ShouldBeGreaterThan(0);

        Turns(response).ShouldAllBe(turn => turn.GetProperty("channel").GetInt32() == 0);
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.EachWithBothSidesHeard), MemberType = typeof(FixtureTheories))]
    public void A_two_channel_fixture_answers_on_both_of_the_numbers_the_contract_fixes(string name)
    {
        using var response = FixtureResponses.Read(name);

        Turns(response).Select(turn => turn.GetProperty("channel").GetInt32()).Distinct().Order()
            .ShouldBe([CapturedAudio.IndexOf(AudioChannel.Loopback), CapturedAudio.IndexOf(AudioChannel.Microphone)]);
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void Turns_run_forwards_and_stay_inside_the_meeting(string name)
    {
        using var response = FixtureResponses.Read(name);
        var seconds = Seconds(response);
        var previous = 0.0;

        foreach (var turn in Turns(response))
        {
            var start = turn.GetProperty("start").GetDouble();
            var end = turn.GetProperty("end").GetDouble();

            start.ShouldBeGreaterThanOrEqualTo(previous);
            end.ShouldBeGreaterThanOrEqualTo(start);
            end.ShouldBeLessThanOrEqualTo(seconds);
            previous = start;
        }
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void Nothing_anybody_said_is_still_in_a_fixture(string name)
    {
        var vocabulary = DeepgramFixtures.Vocabulary();
        using var response = FixtureResponses.Read(name);

        var intruders = Strings(response.RootElement, string.Empty)
            .Where(found => Structure(found.Path) is null)
            .SelectMany(found => Tokens(found.Text).Select(token => (found.Path, Token: token)))
            .Where(found => !vocabulary.Contains(found.Token))
            .Distinct()
            .Take(5)
            .Select(found => $"{found.Path}: {found.Token}")
            .ToArray();

        intruders.ShouldBeEmpty($"{name} holds words that were not substituted");
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void What_a_fixture_holds_that_is_not_speech_is_the_provider_describing_itself(string name)
    {
        using var response = FixtureResponses.Read(name);

        foreach (var (path, text) in Strings(response.RootElement, string.Empty))
        {
            if (Structure(path) is { } shape)
            {
                Regex.IsMatch(text, shape).ShouldBeTrue($"{name}: {path} holds '{text}'");
            }
        }
    }

    [Theory]
    [MemberData(nameof(FixtureTheories.Each), MemberType = typeof(FixtureTheories))]
    public void No_fixture_carries_the_call_that_was_paid_for(string name)
    {
        using var response = FixtureResponses.Read(name);
        var metadata = response.RootElement.GetProperty("metadata");

        metadata.GetProperty("request_id").GetString().ShouldBe("00000000-0000-0000-0000-000000000000");
        metadata.GetProperty("sha256").GetString().ShouldBe(new string('0', 64));
        metadata.GetProperty("created").GetString().ShouldBe("2020-01-01T00:00:00.000Z");
    }

    [GeneratedRegex(@"^(Channel \d+: )?(Speaker \d+: )?")]
    private static partial Regex SpeakerMarker { get; }

    private static double Seconds(JsonDocument response) =>
        response.RootElement.GetProperty("metadata").GetProperty("duration").GetDouble();

    private static JsonElement Alternative(JsonElement channel) => channel.GetProperty("alternatives")[0];

    private static IEnumerable<JsonElement> Turns(JsonDocument response) =>
        response.RootElement.GetProperty("results").GetProperty("utterances").EnumerateArray();

    private static int[] Speakers(JsonDocument response, AudioChannel channel) => Turns(response)
        .Where(turn => turn.GetProperty("channel").GetInt32() == CapturedAudio.IndexOf(channel))
        .Select(turn => turn.GetProperty("speaker").GetInt32())
        .Distinct()
        .Order()
        .ToArray();

    private static IEnumerable<(string Path, string Text)> Strings(JsonElement node, string path)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in node.EnumerateObject())
                {
                    var name = path == ModelInfo ? "*" : property.Name;
                    var below = path.Length == 0 ? name : $"{path}.{name}";
                    foreach (var found in Strings(property.Value, below))
                    {
                        yield return found;
                    }
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in node.EnumerateArray())
                {
                    foreach (var found in Strings(item, path + "[]"))
                    {
                        yield return found;
                    }
                }

                break;

            case JsonValueKind.String:
                yield return (path, node.GetString()!);
                break;

            default:
                break;
        }
    }

    private static string? Structure(string path) => path switch
    {
        "metadata.request_id" => "^0{8}-0{4}-0{4}-0{4}-0{12}$",
        "metadata.sha256" => "^0{64}$",
        "metadata.created" => @"^2020-01-01T00:00:00\.000Z$",

        "metadata.transaction_key" => "^deprecated$",

        "metadata.models[]" or "results.utterances[].id" => Uuid,

        $"{ModelInfo}.*.name" or $"{ModelInfo}.*.arch" or $"{ModelInfo}.*.version"
            => "^[A-Za-z0-9._-]+$",

        _ => null,
    };

    private static IEnumerable<string> Tokens(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var spoken = line[SpeakerMarker.Match(line).Length..];
            foreach (var token in spoken.Split(' '))
            {
                var core = token.Trim().Trim(token.Where(c => !char.IsLetterOrDigit(c)).ToArray());
                if (core.Length > 0)
                {
                    yield return core;
                }
            }
        }
    }
}
