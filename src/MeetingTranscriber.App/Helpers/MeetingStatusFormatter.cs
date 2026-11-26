using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings.Progress;

namespace MeetingTranscriber.App.Helpers;

internal static class MeetingStatusFormatter
{
    public static string Status(MeetingStatus status) => status switch
    {
        MeetingStatus.NoAudio => "Meetings_NoAudio".GetLocalized(),
        MeetingStatus.Recorded => "Meetings_Recorded".GetLocalized(),
        MeetingStatus.Queued => "Meetings_Queued".GetLocalized(),
        MeetingStatus.Transcribing => "Meetings_Transcribing".GetLocalized(),
        MeetingStatus.Transcribed => "Meetings_Transcribed".GetLocalized(),
        MeetingStatus.Summarising => "Meetings_Summarising".GetLocalized(),
        MeetingStatus.Summarised => "Meetings_Summarised".GetLocalized(),
        MeetingStatus.Ignored => "Meetings_Ignored".GetLocalized(),
        MeetingStatus.Stopped => "Meetings_StoppedForAPerson".GetLocalized(),
        _ => throw new InvalidOperationException($"No screen has text for meeting status '{status}'."),
    };

    public static string Action(JobKind kind) => kind switch
    {
        JobKind.Transcribe => "Meetings_Transcribe".GetLocalized(),
        JobKind.Extract => "Meetings_Summarise".GetLocalized(),
        _ => throw new InvalidOperationException($"No screen offers anything for job kind '{kind}'."),
    };

    public static string Failed(JobFailure failure) => failure switch
    {
        JobFailure.NoKeyOnThisMachine => "Meetings_NotSentNoKeyOnThisMachine".GetLocalized(),
        JobFailure.KeyRefused => "Meetings_DeepgramRefusedTheKey".GetLocalized(),
        JobFailure.OutOfCredit => "Meetings_DeepgramAccountOutOfCredit".GetLocalized(),
        JobFailure.OverItsRate => "Meetings_DeepgramAccountOverItsRate".GetLocalized(),
        JobFailure.RequestRefused => "Meetings_DeepgramRefusedTheRequest".GetLocalized(),
        JobFailure.ProviderNotReached => "Meetings_DeepgramWasNotReached".GetLocalized(),
        JobFailure.AudioMissing => "Meetings_NotSentTheAudioIsMissing".GetLocalized(),
        JobFailure.CorpusRefused => "Meetings_NotSentTheCorpusRefused".GetLocalized(),
        JobFailure.ExtractionRefused => "Meetings_TheSummaryWasNotAccepted".GetLocalized(),
        JobFailure.NoSummariserOnThisMachine => "Meetings_NotSentNoSummariserOnThisMachine".GetLocalized(),
        JobFailure.SummariserFailed => "Meetings_TheSummariserDidNotAnswer".GetLocalized(),
        JobFailure.MemoryFileInTheWay => "Meetings_NotSentAMemoryFileWasInTheWay".GetLocalized(),
        _ => throw new InvalidOperationException($"No screen has text for job failure '{failure}'."),
    };
}
