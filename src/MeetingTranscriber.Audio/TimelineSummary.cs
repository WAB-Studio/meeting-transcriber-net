using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio;

public sealed record TimelineSummary(Duration Length, IReadOnlyList<SourceSummary> Sources)
{
    public SourceSummary On(AudioChannel channel) =>
        Sources.FirstOrDefault(source => source.Channel == channel)
        ?? throw new AudioContractException($"This timeline has no {channel} source.");
}

public sealed record SourceSummary(
    AudioChannel Channel,
    double MeasuredRate,
    Duration Missing,
    Duration Waited,
    bool CounterGivenUp,
    bool CounterUndecided,
    int Stretches);
