namespace MeetingTranscriber.Domain.Knowledge;

public enum ExtractionCondition
{
    NotTheSchema = 1,

    InputNotAsPrepared = 2,

    AnotherMeeting = 3,

    SpeakerNotInTheMeeting = 4,

    NoEvidence = 5,

    NoSuchTurn = 6,

    NotTheTurnCited = 7,

    QuoteNotInTheTurn = 8,

    CitedAgainElsewhere = 9,
}
