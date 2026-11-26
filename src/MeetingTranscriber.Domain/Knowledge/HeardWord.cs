namespace MeetingTranscriber.Domain.Knowledge;

public sealed record HeardWord(string Word, int Times, double MeanConfidence);
