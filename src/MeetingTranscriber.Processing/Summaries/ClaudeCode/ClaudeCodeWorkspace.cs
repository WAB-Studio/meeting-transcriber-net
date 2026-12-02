using System.Text;

namespace MeetingTranscriber.Processing.Summaries.ClaudeCode;

// One folder per call holding everything Claude Code may read; it runs with no tools, so the
// prompt carries the same files inline.
internal static class ClaudeCodeWorkspace
{
    private static readonly UTF8Encoding NoBom = new(false);

    public sealed record Written(DirectoryInfo Folder, string Prompt);

    public static Written Build(DirectoryInfo workspaces, ExtractionRequest request)
    {
        var folder = new DirectoryInfo(Path.Combine(workspaces.FullName, Guid.NewGuid().ToString()));
        try
        {
            folder.Create();

            var prompt = new StringBuilder();
            WriteText(folder, prompt, "instructions.md", request.Instructions);
            WriteText(folder, prompt, "schema.md", request.Schema.Document);
            WriteBytes(folder, prompt, "meeting.json", request.Input.Bytes());

            if (request.Correction is { } correction)
            {
                WriteBytes(folder, prompt, "previous-output.json", correction.PreviousOutput);
                WriteText(folder, prompt, "what-was-wrong.md", correction.Feedback);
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

    private static void WriteText(DirectoryInfo folder, StringBuilder prompt, string name, string content)
    {
        File.WriteAllText(Path.Combine(folder.FullName, name), content, NoBom);
        Append(prompt, name, content);
    }

    private static void WriteBytes(DirectoryInfo folder, StringBuilder prompt, string name, byte[] content)
    {
        File.WriteAllBytes(Path.Combine(folder.FullName, name), content);
        Append(prompt, name, NoBom.GetString(content));
    }

    private static void Append(StringBuilder prompt, string name, string content) =>
        prompt.Append("--- ").Append(name).Append(" ---\n").Append(content).Append('\n');
}
