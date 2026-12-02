namespace MeetingTranscriber.Domain.Jobs;

public enum JobFailure
{
    NoKeyOnThisMachine = 1,

    KeyRefused = 2,

    OutOfCredit = 3,

    OverItsRate = 4,

    RequestRefused = 5,

    ProviderNotReached = 6,

    AudioMissing = 7,

    CorpusRefused = 8,

    ExtractionRefused = 9,

    NoSummariserOnThisMachine = 10,

    SummariserFailed = 11,

    MemoryFileInTheWay = 12,
}
