namespace MeetingTranscriber.Domain.Meetings;

public enum AudioAvailability
{
    NoneYet = 1,
    NotWhereTheCorpusSaysItIs = 2,
    Playable = 3,
    Removed = 4,
}
