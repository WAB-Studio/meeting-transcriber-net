using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Presentation;

namespace MeetingTranscriber.App.Helpers;

internal static class MeetingStatusFormatter
{
    public static UiText Status(MeetingStatus status) => status switch
    {
        MeetingStatus.NoAudio => UiTexts.NoAudio,
        MeetingStatus.Recorded => UiTexts.Recorded,
        MeetingStatus.Queued => UiTexts.Queued,
        MeetingStatus.Transcribing => UiTexts.Transcribing,
        MeetingStatus.Transcribed => UiTexts.Transcribed,
        MeetingStatus.Summarising => UiTexts.Summarising,
        MeetingStatus.Summarised => UiTexts.Summarised,
        MeetingStatus.Ignored => UiTexts.Ignored,
        MeetingStatus.Stopped => UiTexts.StoppedForAPerson,
        _ => throw new InvalidOperationException($"No screen has text for meeting status '{status}'."),
    };

    public static UiText Action(JobKind kind) => kind switch
    {
        JobKind.Transcribe => UiTexts.Transcribe,
        JobKind.Extract => UiTexts.Summarise,
        _ => throw new InvalidOperationException($"No screen offers anything for job kind '{kind}'."),
    };

    public static UiText Failed(JobFailure failure) => failure switch
    {
        JobFailure.NoKeyOnThisMachine => UiTexts.NotSentNoKeyOnThisMachine,
        JobFailure.KeyRefused => UiTexts.DeepgramRefusedTheKey,
        JobFailure.OutOfCredit => UiTexts.DeepgramAccountOutOfCredit,
        JobFailure.OverItsRate => UiTexts.DeepgramAccountOverItsRate,
        JobFailure.RequestRefused => UiTexts.DeepgramRefusedTheRequest,
        JobFailure.ProviderNotReached => UiTexts.DeepgramWasNotReached,
        JobFailure.AudioMissing => UiTexts.NotSentTheAudioIsMissing,
        JobFailure.CorpusRefused => UiTexts.NotSentTheCorpusRefused,
        JobFailure.ExtractionRefused => UiTexts.TheSummaryWasNotAccepted,
        JobFailure.NoSummariserOnThisMachine => UiTexts.NotSentNoSummariserOnThisMachine,
        JobFailure.SummariserFailed => UiTexts.TheSummariserDidNotAnswer,
        JobFailure.MemoryFileInTheWay => UiTexts.NotSentAMemoryFileWasInTheWay,
        _ => throw new InvalidOperationException($"No screen has text for job failure '{failure}'."),
    };
}
