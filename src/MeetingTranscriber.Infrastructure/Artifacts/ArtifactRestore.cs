using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public sealed record Restoration(
    string Sha256,
    IReadOnlyList<string> PutBack,
    IReadOnlyList<string> AlreadyThere);

public static class ArtifactRestore
{
    public static Restoration Restore(CorpusDbContext context, FileInfo offered, UtcTimestamp now)
    {
        using var bytes = offered.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        return Restore(context, bytes, now);
    }

    // One stream for the hash and every copy, so what matched the rows is what lands on disk.
    public static Restoration Restore(CorpusDbContext context, Stream bytes, UtcTimestamp now)
    {
        bytes.Position = 0;
        var sha256 = CorpusFiles.Sha256Of(bytes);

        var recorded = context.Artifacts
            .Where(artifact => artifact.Sha256 == sha256)
            .OrderBy(artifact => artifact.RelativePath)
            .ToList();

        if (recorded.Count == 0)
        {
            throw new ArtifactException(
                $"Nothing in this corpus is {sha256}. It may be a file of another corpus, or a "
                + "version of this one that was never confirmed here.");
        }

        var putBack = new List<string>();
        var alreadyThere = new List<string>();

        // Every row with these bytes, not the first: the same bytes under two paths are restored to both.
        foreach (var artifact in recorded)
        {
            if (CorpusFiles.Locate(context.Root, artifact.RelativePath).Exists)
            {
                alreadyThere.Add(artifact.RelativePath);
                continue;
            }

            bytes.Position = 0;
            DurableArtifact.Write(
                context, artifact.MeetingId, artifact.Kind, artifact.RelativePath, now, bytes.CopyTo);
            putBack.Add(artifact.RelativePath);
        }

        return new Restoration(sha256, putBack, alreadyThere);
    }
}
