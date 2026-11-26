namespace MeetingTranscriber.Processing.Summaries.ClaudeCode;

public static class ClaudeCodeExecutable
{
    public static readonly IReadOnlyList<string> Names = ["claude.exe", "claude.cmd"];

    public static FileInfo? Find(FileInfo? chosen, string? path)
    {
        if (chosen is not null)
        {
            return chosen;
        }

        foreach (var folder in (path ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in Names)
            {
                var candidate = new FileInfo(Path.Combine(folder, name));
                if (candidate.Exists)
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
