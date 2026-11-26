using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Knowledge;

public static class SpeakerLabels
{
    public static string For(AudioChannel? channel, int speaker) => channel is null
        ? $"speaker_{speaker}"
        : $"ch{CapturedAudio.IndexOf(channel.Value)}:speaker_{speaker}";
}
