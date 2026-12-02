using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public enum ArtifactState
{
    Unfinished = 1,

    Unrecorded = 2,

    Missing = 3,

    Changed = 4,

    Spooled = 5,

    Superseded = 6,
}

public sealed record ArtifactFinding(ArtifactState State, string RelativePath, string Detail)
{
    public override string ToString() => $"{State}: {RelativePath}: {Detail}";
}

public sealed record SweepResult(IReadOnlyList<string> Removed, IReadOnlyList<string> Left);

public static class ArtifactReconciler
{
    public static IReadOnlyList<ArtifactFinding> Check(CorpusDbContext context, bool verifyContents)
    {
        var root = context.Root;
        var findings = new List<ArtifactFinding>();
        var recorded = context.Artifacts
            .AsNoTracking()
            .Select(artifact => new
            {
                artifact.RelativePath,
                artifact.ByteSize,
                artifact.Sha256,
            })
            .ToList();

        // The disk spells a name in whatever case it likes and the row keeps the case it was written
        // with; on NTFS those are one file.
        var known = new HashSet<string>(CorpusFiles.PathComparer);

        foreach (var artifact in recorded.OrderBy(artifact => artifact.RelativePath, StringComparer.Ordinal))
        {
            known.Add(artifact.RelativePath);
            var file = CorpusFiles.Locate(root, artifact.RelativePath);

            if (!file.Exists)
            {
                findings.Add(new ArtifactFinding(
                    ArtifactState.Missing,
                    artifact.RelativePath,
                    "the corpus has a row for it and the file is not there"));
                continue;
            }

            if (file.Length != artifact.ByteSize)
            {
                findings.Add(new ArtifactFinding(
                    ArtifactState.Changed,
                    artifact.RelativePath,
                    $"the row says {artifact.ByteSize} bytes and the file is {file.Length}"));
                continue;
            }

            if (verifyContents && !string.Equals(
                    CorpusFiles.Sha256Of(file), artifact.Sha256, StringComparison.Ordinal))
            {
                findings.Add(new ArtifactFinding(
                    ArtifactState.Changed,
                    artifact.RelativePath,
                    "the file is the size the row says and not the content it says"));
            }
        }

        findings.AddRange(OnDisk(root, known));
        return findings;
    }

    public static SweepResult Sweep(CorpusDbContext context)
    {
        var root = context.Root;
        var removed = new List<string>();
        var left = new List<string>();
        var takeable = Walk(root)
            .Where(file => CorpusFiles.IsUnfinished(file.Name) || ReplacementIsBack(file));

        foreach (var file in takeable)
        {
            var relativePath = CorpusFiles.RelativePathOf(root, file);
            try
            {
                // A read-only bit from a backup medium refuses the delete just as a live handle does.
                file.IsReadOnly = false;
                File.Delete(file.FullName);
                removed.Add(relativePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Beside a running app this is a write still in progress holding its temporary.
                left.Add(relativePath);
            }
        }

        removed.Sort(StringComparer.Ordinal);
        left.Sort(StringComparer.Ordinal);
        return new SweepResult(removed, left);
    }

    private static bool ReplacementIsBack(FileInfo aside) =>
        CorpusFiles.DestinationOfSuperseded(aside) is { } destination && destination.Exists;

    private static IEnumerable<ArtifactFinding> OnDisk(DirectoryInfo root, HashSet<string> known)
    {
        foreach (var file in Walk(root))
        {
            var relativePath = CorpusFiles.RelativePathOf(root, file);

            if (CorpusFiles.IsUnfinished(file.Name))
            {
                yield return new ArtifactFinding(
                    ArtifactState.Unfinished,
                    relativePath,
                    "a write that never finished; it is not an artifact and can be removed");
                continue;
            }

            if (CorpusFiles.DestinationOfSuperseded(file) is { } destination)
            {
                yield return new ArtifactFinding(
                    ArtifactState.Superseded,
                    relativePath,
                    destination.Exists
                        ? "the copy a replace moved aside and did not get to remove; the file that "
                        + "replaced it is back, so a sweep is what takes it from here"
                        : "the copy a replace moved aside and did not get to remove; the file it "
                        + "came out of is not there, so this is the last one of what that derived "
                        + "file held and a rebuild is what puts it back");
                continue;
            }

            // Being removed is a discarded recording whose delete did not finish: nothing offers or
            // cleans it, so a finding about it would never go away.
            if (known.Contains(relativePath) || CorpusFiles.IsBeingRemoved(relativePath))
            {
                continue;
            }

            if (CorpusFiles.NameInASpoolFolder(relativePath) is { } name)
            {
                var what = RecordingFiles.Classify(name);

                if (what is SpoolFile.Mark)
                {
                    continue;
                }

                if (SpooledFinding(what, relativePath) is { } spooled)
                {
                    yield return spooled;
                    continue;
                }
            }

            yield return new ArtifactFinding(
                ArtifactState.Unrecorded,
                relativePath,
                "the file is there and the corpus has no row for it; it may be the only copy");
        }
    }

    private static ArtifactFinding? SpooledFinding(SpoolFile what, string relativePath) => what switch
    {
        SpoolFile.Blocks => new ArtifactFinding(
            ArtifactState.Spooled,
            relativePath,
            "blocks of a recording in the spool, and no artifact row points at this file; if they "
            + "are the only copy of that audio, recovering it is a decision"),

        SpoolFile.Manifest => new ArtifactFinding(
            ArtifactState.Spooled,
            relativePath,
            "what a recording in the spool wrote down about itself when it started — which meeting "
            + "its blocks are, and what was on each channel; it holds no audio, and no artifact row "
            + "points at it"),

        SpoolFile.Changes => new ArtifactFinding(
            ArtifactState.Spooled,
            relativePath,
            "what somebody moved while a recording in the spool was running; it holds no audio, and "
            + "no artifact row points at it"),

        SpoolFile.Pauses => new ArtifactFinding(
            ArtifactState.Spooled,
            relativePath,
            "when a recording in the spool was paused and carried on, which the meeting leaves out; "
            + "it holds no audio, and no artifact row points at it"),

        SpoolFile.Audio => new ArtifactFinding(
            ArtifactState.Spooled,
            relativePath,
            "a playable copy in the spool, and no artifact row points at this file; if it was "
            + "poured out of this folder's blocks, a recovery is about them and not about this"),

        _ => null,
    };

    private static IEnumerable<FileInfo> Walk(DirectoryInfo root) =>
        new[] { CorpusFiles.Meetings, CorpusFiles.Spool }
            .Select(folder => new DirectoryInfo(Path.Combine(root.FullName, folder)))
            .Where(folder => folder.Exists)
            .SelectMany(folder => folder.EnumerateFiles("*", SearchOption.AllDirectories))
            .OrderBy(file => file.FullName, StringComparer.Ordinal);
}
