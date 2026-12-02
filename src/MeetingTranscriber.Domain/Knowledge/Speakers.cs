using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Knowledge;

public static class Speakers
{
    // The microphone settles the user only when it caught exactly one speaker: two people in one
    // room share it, and guessing would put the user's name on somebody else's words.
    public static string? Resolve(SourceProfile profile, IEnumerable<SpeechSegment> segments)
    {
        if (profile.MicrophoneChannel() is not { } microphone)
        {
            return null;
        }

        var onMicrophone = segments
            .Where(segment => segment.Channel == microphone && !string.IsNullOrWhiteSpace(segment.Text))
            .Select(segment => segment.SpeakerLabel)
            .Distinct()
            .ToArray();

        return onMicrophone.Length == 1 ? onMicrophone[0] : null;
    }
}
