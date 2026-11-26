using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Knowledge;

public static class SpeakerLabels
{
    public static string For(AudioChannel? channel, int speaker)
    {
        if (speaker < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(speaker), speaker, "A provider numbers speakers from zero.");
        }

        return channel is null
            ? $"speaker_{speaker}"
            : $"ch{CapturedAudio.IndexOf(channel.Value)}:speaker_{speaker}";
    }
}
