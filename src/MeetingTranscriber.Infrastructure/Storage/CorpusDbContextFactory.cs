using Microsoft.EntityFrameworkCore.Design;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class CorpusDbContextFactory : IDesignTimeDbContextFactory<CorpusDbContext>
{
    public CorpusDbContext CreateDbContext(string[] args) =>
        new(CorpusDatabase.OptionsFor(
            new DirectoryInfo(Path.Combine(Path.GetTempPath(), "meeting-transcriber-design"))));
}
