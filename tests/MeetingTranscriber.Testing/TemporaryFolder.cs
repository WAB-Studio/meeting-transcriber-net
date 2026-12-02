namespace MeetingTranscriber.Testing;

public sealed class TemporaryFolder : IDisposable
{
    public TemporaryFolder()
    {
        Folder = new DirectoryInfo(Path.Combine(
            Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));
        Folder.Create();
    }

    public DirectoryInfo Folder { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder.FullName, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
