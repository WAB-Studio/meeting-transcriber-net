using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

public sealed class CorpusOutsideApplicationData : IDisposable
{
    public CorpusOutsideApplicationData(string named)
    {
        Root = new DirectoryInfo(Path.Combine(
            AppContext.BaseDirectory, named, Guid.NewGuid().ToString("n")[..8]));

        if (CorpusLocation.GoesWhenThePackageDoes(Root.FullName))
        {
            throw new InvalidOperationException(
                $"'{Root.FullName}' is where this suite puts a corpus, and a corpus there is "
                + "refused for being under this user's application data. Whatever is being "
                + "asserted, that refusal is what would be proved instead.");
        }

        Root.Create();
    }

    public DirectoryInfo Root { get; }

    public CorpusLocation Location => new(
        new FileInfo(Path.Combine(Root.FullName, "nothing-here", CorpusLocation.SettingName)),
        Root);

    public CorpusDbContext OpenMigrated() => CorpusDatabase.OpenMigrated(Root);

    public void Dispose()
    {
        CorpusDatabase.ClearPoolsFor(Root);

        try
        {
            Directory.Delete(Root.FullName, recursive: true);
        }
        catch (Exception left) when (left is IOException or UnauthorizedAccessException)
        {
        }
    }
}
