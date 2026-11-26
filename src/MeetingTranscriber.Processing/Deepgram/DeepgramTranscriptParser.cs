using System.Text.Json;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Processing.Deepgram;

// Reads a paid response from disk: everything in it is checked, since it came from outside.
public static class DeepgramTranscriptParser
{
    public static DeepgramTranscript ParseFile(string path, SourceProfile profile)
    {
        using var response = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Parse(response, profile);
    }

    public static IReadOnlyList<WordAsHeard> ParseWordsFile(string path)
    {
        using var response = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ParseWords(response);
    }

    public static IReadOnlyList<WordAsHeard> ParseWords(Stream response)
    {
        using var document = Read(() => JsonDocument.Parse(response));
        var root = document.RootElement;
        if (root.ValueKind is not JsonValueKind.Object)
        {
            throw Malformed($"the whole response is {root.ValueKind} and has to be an object.");
        }

        var heard = new List<WordAsHeard>();
        var results = Property(root, "results", JsonValueKind.Object);
        foreach (var utterance in Property(results, "utterances", JsonValueKind.Array).EnumerateArray())
        {
            if (utterance.ValueKind is not JsonValueKind.Object
                || !utterance.TryGetProperty("words", out var words) || words.ValueKind is not JsonValueKind.Array)
            {
                continue;
            }

            foreach (var word in words.EnumerateArray())
            {
                if (word.ValueKind is not JsonValueKind.Object
                    || !word.TryGetProperty("confidence", out var confidence)
                    || confidence.ValueKind is not JsonValueKind.Number
                    || !confidence.TryGetDouble(out var sure))
                {
                    continue;
                }

                var written = WrittenAs(word);
                if (written is not null)
                {
                    heard.Add(new WordAsHeard(written, sure));
                }
            }
        }

        return heard;
    }

    private static string? WrittenAs(JsonElement word)
    {
        foreach (var name in new[] { "punctuated_word", "word" })
        {
            if (word.TryGetProperty(name, out var property) && property.ValueKind is JsonValueKind.String)
            {
                return property.GetString();
            }
        }

        return null;
    }

    public static DeepgramTranscript Parse(Stream response, SourceProfile profile)
    {
        using var document = Read(() => JsonDocument.Parse(response));
        return Parse(document.RootElement, profile);
    }

    public static DeepgramTranscript Parse(string response, SourceProfile profile)
    {
        using var document = Read(() => JsonDocument.Parse(response));
        return Parse(document.RootElement, profile);
    }

    private static DeepgramTranscript Parse(JsonElement root, SourceProfile profile)
    {
        if (root.ValueKind is not JsonValueKind.Object)
        {
            throw Malformed($"the whole response is {root.ValueKind} and has to be an object.");
        }

        var metadata = Property(root, "metadata", JsonValueKind.Object);
        var results = Property(root, "results", JsonValueKind.Object);

        var channelCount = Integer(metadata, "channels");
        // Checked against what Deepgram says it transcribed: two channels read as one track would
        // put both sides of a call on one nameless speaker.
        profile.EnsureChannelCount(channelCount);

        var transcripts = TranscriptPerChannel(results, channelCount);
        var speakers = new SortedSet<int>[channelCount];
        for (var index = 0; index < channelCount; index++)
        {
            speakers[index] = new SortedSet<int>();
        }

        var segments = new List<SpeechSegment>();
        foreach (var utterance in Property(results, "utterances", JsonValueKind.Array).EnumerateArray())
        {
            var index = Integer(utterance, "channel");
            if (index < 0 || index >= channelCount)
            {
                throw Malformed(
                    $"an utterance is on channel {index} and the response has {channelCount}.");
            }

            var start = Seconds(utterance, "start");
            var end = Seconds(utterance, "end");
            if (end < start)
            {
                throw Malformed($"an utterance starts at {start} and ends at {end}.");
            }

            var speaker = Integer(utterance, "speaker");
            var text = Text(utterance, "transcript");

            // A blank utterance is not being heard: a channel of only those carried nobody.
            if (!string.IsNullOrWhiteSpace(text))
            {
                speakers[index].Add(speaker);
            }

            var channel = ChannelAt(index, channelCount);
            segments.Add(new SpeechSegment(
                start,
                end,
                channel,
                SpeakerLabels.For(channel, speaker),
                text,
                Confidence(utterance)));
        }

        var channels = new TranscribedChannel[channelCount];
        for (var index = 0; index < channelCount; index++)
        {
            var silent = string.IsNullOrWhiteSpace(transcripts[index]);
            // The response says twice whether a channel carried speech; the halves disagreeing means
            // one of them is being read wrong.
            if (silent != (speakers[index].Count == 0))
            {
                throw Malformed(silent
                    ? $"channel {index} has an empty transcript and utterances on it."
                    : $"channel {index} has a transcript and no utterances on it.");
            }

            var channel = ChannelAt(index, channelCount);
            channels[index] = new TranscribedChannel(
                index,
                channel,
                speakers[index].Select(speaker => SpeakerLabels.For(channel, speaker)).ToArray());
        }

        return new DeepgramTranscript(profile, Seconds(metadata, "duration"), channels, segments);
    }

    private static AudioChannel? ChannelAt(int index, int channelCount) =>
        channelCount > 1 ? CapturedAudio.ChannelAt(index) : null;

    private static string[] TranscriptPerChannel(JsonElement results, int channelCount)
    {
        var channels = Property(results, "channels", JsonValueKind.Array);
        if (channels.GetArrayLength() != channelCount)
        {
            throw Malformed(
                $"it claims {channelCount} channel(s) and carries {channels.GetArrayLength()}.");
        }

        return channels.EnumerateArray()
            .Select(channel =>
            {
                var alternatives = Property(channel, "alternatives", JsonValueKind.Array);
                return alternatives.GetArrayLength() > 0
                    ? Text(alternatives[0], "transcript")
                    : throw Malformed("a channel came back with no alternatives.");
            })
            .ToArray();
    }

    private static JsonDocument Read(Func<JsonDocument> parse)
    {
        try
        {
            return parse();
        }
        catch (JsonException broken)
        {
            throw Malformed("the JSON is not valid, and a response that stops early looks like this.", broken);
        }
    }

    private static JsonElement Property(JsonElement owner, string name, JsonValueKind kind)
    {
        if (!owner.TryGetProperty(name, out var property))
        {
            throw Malformed($"there is no '{name}' in it.");
        }

        if (property.ValueKind != kind)
        {
            throw Malformed($"'{name}' is {property.ValueKind} and has to be {kind}.");
        }

        return property;
    }

    private static int Integer(JsonElement owner, string name)
    {
        var property = Property(owner, name, JsonValueKind.Number);
        return property.TryGetInt32(out var value)
            ? value
            : throw Malformed($"'{name}' is {property} and has to be a whole number.");
    }

    private static Duration Seconds(JsonElement owner, string name)
    {
        var property = Property(owner, name, JsonValueKind.Number);
        return property.TryGetDouble(out var seconds) && seconds >= 0
            ? Duration.FromSeconds(seconds)
            : throw Malformed($"'{name}' is {property} and has to be a length in seconds.");
    }

    private static string Text(JsonElement owner, string name) =>
        Property(owner, name, JsonValueKind.String).GetString()!;

    private static double? Confidence(JsonElement utterance) =>
        utterance.TryGetProperty("confidence", out var confidence)
        && confidence.ValueKind is JsonValueKind.Number
        && confidence.TryGetDouble(out var value)
            ? value
            : null;

    private static DeepgramResponseException Malformed(string what) =>
        new($"This is not a Deepgram response the parser can read: {what}");

    private static DeepgramResponseException Malformed(string what, Exception cause) =>
        new($"This is not a Deepgram response the parser can read: {what}", cause);
}
