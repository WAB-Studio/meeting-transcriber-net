using System.Text.Json;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Tests.Fixtures;

public static class FixtureResponses
{
    public static IReadOnlyList<SpeechSegment> Segments(string name)
    {
        using var response = Read(name);
        var multichannel = DeepgramFixtures.ProfileOf(name) is SourceProfile.Multichannel;

        return response.RootElement.GetProperty("results").GetProperty("utterances").EnumerateArray()
            .Select(turn =>
            {
                var channel = multichannel
                    ? CapturedAudio.ChannelAt(turn.GetProperty("channel").GetInt32())
                    : (AudioChannel?)null;

                return new SpeechSegment(
                    Duration.FromSeconds(turn.GetProperty("start").GetDouble()),
                    Duration.FromSeconds(turn.GetProperty("end").GetDouble()),
                    channel,
                    SpeakerLabels.For(channel, turn.GetProperty("speaker").GetInt32()),
                    turn.GetProperty("transcript").GetString()!);
            })
            .ToArray();
    }

    public static JsonDocument Read(string name)
    {
        using var stream = File.OpenRead(DeepgramFixtures.PathOf(name));
        return JsonDocument.Parse(stream);
    }
}
