using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Processing.Summaries.ClaudeCode;

namespace MeetingTranscriber.App.Services;

public sealed class ClaudeCodeService(ApplicationHome home)
{
    public FileInfo? Executable() => ClaudeCodeExecutable.Find(home.ClaudeCode.Chosen(), Environment.GetEnvironmentVariable("PATH"));

    public void Choose(FileInfo executable) => home.ClaudeCode.Choose(executable);

    public ISummaryProvider Provider() => ClaudeCodeSummaries.OnThisMachine(Executable);

    public FileInfo? MemoryFileInTheWay() => ClaudeCodeSummaries.OnThisMachine(Executable).MemoryFileInTheWay();
}
