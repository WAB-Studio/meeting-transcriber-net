namespace MeetingTranscriber.Domain.Meetings;

public sealed record ShapeNames(
    IReadOnlyDictionary<MeetingNodeRole, IReadOnlyList<PlaceName>> Levels,
    IReadOnlyList<PlaceName> Somebody);
