using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Timeline;

public sealed record TimelineSummary(Duration Length, IReadOnlyList<SourceSummary> Sources);

public sealed record SourceSummary(
    AudioChannel Channel,
    double MeasuredRate,
    Duration Missing,
    Duration Waited,
    bool CounterGivenUp,
    bool CounterUndecided,
    int Stretches);
