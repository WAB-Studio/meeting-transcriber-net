using MeetingTranscriber.Processing.Summaries;

namespace MeetingTranscriber.App.Services;

public interface IClaudeCodeService
{
    FileInfo? Executable();

    void Choose(FileInfo executable);

    ISummaryProvider Provider();

    FileInfo? MemoryFileInTheWay();
}
