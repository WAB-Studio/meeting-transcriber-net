using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Processing.Summaries.ClaudeCode;

namespace MeetingTranscriber.App.Services;

internal static class ClaudeCodeService
{
    public static FileInfo? WhereClaudeCodeIs() => ClaudeCodeExecutable.Find(
        App.Home.ClaudeCode.Chosen(), Environment.GetEnvironmentVariable("PATH"));

    public static ISummaryProvider Provider() => ClaudeCodeSummaries.OnThisMachine(WhereClaudeCodeIs);

    public static FileInfo? MemoryFileInTheWay() => ClaudeCodeSummaries.OnThisMachine(WhereClaudeCodeIs).MemoryFileInTheWay();
}
