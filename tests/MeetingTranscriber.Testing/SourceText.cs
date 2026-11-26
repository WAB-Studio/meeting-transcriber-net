namespace MeetingTranscriber.Testing;

public static class SourceText
{
    public static string WithoutProse(FileInfo file) =>
        string.Join('\n', File.ReadLines(file.FullName).Where(line => !IsProse(line)));

    public static bool IsProse(string line) =>
        line.TrimStart() is var start
        && (start.StartsWith("//", StringComparison.Ordinal)
            || start.StartsWith('*')
            || start.StartsWith("/*", StringComparison.Ordinal));
}
