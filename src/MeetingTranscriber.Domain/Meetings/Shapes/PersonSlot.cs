namespace MeetingTranscriber.Domain.Meetings.Shapes;

public sealed record PersonSlot(bool Attended, bool Subject, PlaceName Name);
