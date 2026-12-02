using MeetingTranscriber.Domain.Meetings.Classification;

namespace MeetingTranscriber.Domain.Meetings.Shapes;

public sealed record ShapeNames(
    IReadOnlyDictionary<MeetingNodeRole, IReadOnlyList<PlaceName>> Levels,
    IReadOnlyList<PlaceName> Somebody);
