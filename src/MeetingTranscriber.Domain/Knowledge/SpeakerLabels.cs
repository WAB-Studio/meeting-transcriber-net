using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Knowledge;

// The stored form of a speaker and the key speaker_assignments hangs off. Deepgram numbers
// speakers within a channel, so the channel is part of the label (`ch1:speaker_0`); only a
// diarized single track has labels without one.
public static partial class SpeakerLabels
{
    public static string For(AudioChannel? channel, int speaker) => channel is null
        ? $"speaker_{speaker}"
        : $"ch{CapturedAudio.IndexOf(channel.Value)}:speaker_{speaker}";

    // A summary names a voice by its label; whoever reads it puts the person on that voice in its place.
    public static string Replace(string text, Func<string, string> name) =>
        Label().Replace(text, label => name(label.Value));

    [GeneratedRegex(@"\b(?:ch\d+:)?speaker_\d+\b")]
    private static partial Regex Label();
}
