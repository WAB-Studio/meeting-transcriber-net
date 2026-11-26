using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Processing.Deepgram;

public sealed record TranscribedChannel(
    int Index,
    AudioChannel? Channel,
    IReadOnlyList<string> SpeakerLabels)
{
    public bool CarriedSpeech => SpeakerLabels.Count > 0;
}

public sealed record DeepgramTranscript(
    SourceProfile Profile,
    Duration Audio,
    IReadOnlyList<TranscribedChannel> Channels,
    IReadOnlyList<SpeechSegment> Segments)
{
    public IEnumerable<TranscribedChannel> SilentChannels =>
        Channels.Where(channel => !channel.CarriedSpeech);
}
