namespace MeetingTranscriber.Domain.Knowledge;

public sealed record SuspectWord(
    string Word, int Times, double MeanConfidence, string LooksLike, int LooksLikeTimes);
