namespace MeetingTranscriber.Domain.Meetings;

public sealed record PersonSlot(bool Attended, bool Subject, PlaceName Name);
