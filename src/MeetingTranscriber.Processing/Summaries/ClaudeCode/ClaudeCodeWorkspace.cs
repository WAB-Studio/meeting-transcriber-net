using System.Text;

namespace MeetingTranscriber.Processing.Summaries.ClaudeCode;

// One folder per call holding everything Claude Code may read; it runs with no tools, so the
// prompt carries the same files inline.
internal static class ClaudeCodeWorkspace
{
    private static readonly UTF8Encoding NoBom = new(false);

    public sealed record Written(DirectoryInfo Folder, string Prompt);

    public static Written Build(DirectoryInfo workspaces, IEnumerable<(string Name, string Content)> files)
    {
        var folder = new DirectoryInfo(Path.Combine(workspaces.FullName, Guid.NewGuid().ToString()));
        try
        {
            folder.Create();

            var prompt = new StringBuilder();
            foreach (var (name, content) in files)
            {
                File.WriteAllText(Path.Combine(folder.FullName, name), content, NoBom);
                prompt.Append("--- ").Append(name).Append(" ---\n").Append(content).Append('\n');
            }

            return new Written(folder, prompt.ToString());
        }
        catch
        {
            TryDelete(folder);
            throw;
        }
    }

    public static void TryDelete(DirectoryInfo folder)
    {
        try
        {
            Directory.Delete(folder.FullName, recursive: true);
        }
        catch (Exception left) when (left is IOException or UnauthorizedAccessException)
        {
        }
    }
}
