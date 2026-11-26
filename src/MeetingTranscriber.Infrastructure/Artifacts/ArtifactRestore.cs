using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public sealed class ArtifactRestoreException(string message) : Exception(message);

public sealed record Restoration(
    string Sha256,
    IReadOnlyList<string> PutBack,
    IReadOnlyList<string> AlreadyThere);

public static class ArtifactRestore
{
    public static Restoration Restore(CorpusDbContext context, FileInfo offered, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(offered);

        offered.Refresh();
        if (!offered.Exists)
        {
            throw new ArtifactRestoreException($"There is nothing at '{offered.FullName}' to put back.");
        }

        using var bytes = offered.Open(new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
        });

        return Restore(context, bytes, $"'{offered.FullName}'", now);
    }

    public static Restoration Restore(CorpusDbContext context, Stream bytes, UtcTimestamp now) =>
        Restore(context, bytes, "what was handed over", now);

    private static Restoration Restore(
        CorpusDbContext context,
        Stream bytes,
        string whereFrom,
        UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bytes);

        bytes.Position = 0;
        var sha256 = CorpusFiles.Sha256Of(bytes);

        var recorded = context.Artifacts
            .Where(artifact => artifact.Sha256 == sha256)
            .OrderBy(artifact => artifact.RelativePath)
            .ToList();

        if (recorded.Count == 0)
        {
            throw new ArtifactRestoreException(
                $"Nothing in this corpus is {sha256}. What is in {whereFrom} may be a file of "
                + "another corpus, or a version of this one that was never confirmed here — either "
                + "way, no row of this corpus is asking for it.");
        }

        var putBack = new List<string>();
        var alreadyThere = new List<string>();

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
