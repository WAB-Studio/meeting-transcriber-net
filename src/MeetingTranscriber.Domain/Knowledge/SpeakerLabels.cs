using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Knowledge;

// The stored form of a speaker and the key speaker_assignments hangs off. Deepgram numbers
// speakers within a channel, so the channel is part of the label (`ch1:speaker_0`); only a
// diarized single track has labels without one.
public static class SpeakerLabels
{
    public static string For(AudioChannel? channel, int speaker) => channel is null
        ? $"speaker_{speaker}"
        : $"ch{CapturedAudio.IndexOf(channel.Value)}:speaker_{speaker}";
}
