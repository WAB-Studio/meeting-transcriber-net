using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;

namespace MeetingTranscriber.Domain.Knowledge;

public sealed record SpeakerResolution(string? Mine, IReadOnlyList<string> NeedingAPerson)
{
    public bool NeedsAPerson => NeedingAPerson.Count > 0;
}

public static class Speakers
{
    public static SpeakerResolution Resolve(SourceProfile profile, IEnumerable<SpeechSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        var microphone = profile.MicrophoneChannel();
        var heard = segments
            .Where(segment => !string.IsNullOrWhiteSpace(segment.Text))
            .Select(segment => (segment.Channel, segment.SpeakerLabel))
            .Distinct()
            .OrderBy(speaker => speaker.SpeakerLabel, StringComparer.Ordinal)
            .ToArray();

        var onMicrophone = heard
            .Where(speaker => microphone is not null && speaker.Channel == microphone)
            .Select(speaker => speaker.SpeakerLabel)
            .ToArray();

        var mine = onMicrophone.Length == 1 ? onMicrophone[0] : null;

        return new SpeakerResolution(
            mine,
            heard.Select(speaker => speaker.SpeakerLabel).Where(label => label != mine).ToArray());
    }
}
