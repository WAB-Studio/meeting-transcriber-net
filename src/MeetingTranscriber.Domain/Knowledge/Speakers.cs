using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Domain.Knowledge;

public static class Speakers
{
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
