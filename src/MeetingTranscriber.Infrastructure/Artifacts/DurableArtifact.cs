using System.Security.Cryptography;
using System.Text;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Artifacts;

public sealed class ArtifactException(string message) : Exception(message);

public static class DurableArtifact
{
    public static Artifact Write(
        CorpusDbContext context,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        UtcTimestamp now,
        Action<Stream> contents)
    {
        using var staged = StagedArtifact.Stage(context, meetingId, kind, relativePath, contents);
        return staged.Commit(now);
    }

    // Takes a file already standing at its destination without rewriting it: a finish cut off
    // between the rename and the commit leaves exactly that, and the caller has just hashed it.
    public static Artifact Adopt(
        CorpusDbContext context,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        long byteSize,
        string sha256,
        UtcTimestamp now)
    {
        var artifact = new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meetingId,
            Kind = kind,
            Origin = kind.OriginOf(),
            RelativePath = relativePath,
            ByteSize = byteSize,
            Sha256 = sha256,
            ConfirmedAt = now,
        };
        context.Artifacts.Add(artifact);
        return artifact;
    }

    public static IReadOnlyList<Artifact> WriteAllText(
        CorpusDbContext context,
        Guid meetingId,
        UtcTimestamp now,
        params (ArtifactKind Kind, string RelativePath, string Text)[] files)
    {
        var staged = new List<StagedArtifact>(files.Length);
        try
        {
            foreach (var (kind, relativePath, text) in files)
            {
                staged.Add(StagedArtifact.Stage(context, meetingId, kind, relativePath, stream =>
                {
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
                    writer.Write(text);
                }));
            }

            return StagedArtifact.CommitAll(now, [.. staged]);
        }
        finally
        {
            foreach (var pending in staged)
            {
                pending.Dispose();
            }
        }
    }
}

// Every artifact reaches the corpus the same way: write a temporary beside the destination, flush it
// to disk, read it back and compare hashes, then rename it into place and record the row.
public sealed class StagedArtifact : IDisposable
{
    private readonly CorpusDbContext _corpus;
    private readonly Guid _meetingId;
    private readonly ArtifactKind _kind;
    private readonly string _relativePath;
    private readonly long _byteSize;
    private readonly string _sha256;
    private FileInfo? _temporary;
    private FileStream? _held;

    private StagedArtifact(
        CorpusDbContext corpus,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        FileInfo temporary,
        FileStream held,
        string sha256)
    {
        _corpus = corpus;
        _meetingId = meetingId;
        _kind = kind;
        _relativePath = relativePath;
        _temporary = temporary;
        _held = held;
        _byteSize = temporary.Length;
        _sha256 = sha256;
    }

    public static StagedArtifact Stage(
        CorpusDbContext corpus,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        Action<Stream> contents)
    {
        var destination = CorpusFiles.Locate(corpus.Root, relativePath);
        destination.Directory!.Create();

        var temporary = CorpusFiles.UnfinishedBeside(destination);
        FileStream? held = null;

        try
        {
            // Held open without FileShare.Delete until the move, so nothing can remove or swap the
            // temporary between the check below and the rename.
            held = new FileStream(
                temporary.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.Read);

            string intended;
            using (var hashing = new HashingStream(held))
            {
                contents(hashing);
                hashing.Flush();
                intended = hashing.Hex();
            }

            // Without this the bytes sit in a cache the OS may lose, and the read-back would check
            // the cache rather than the disk.
            held.Flush(flushToDisk: true);

            temporary.Refresh();
            string written;
            using (var readBack = new FileStream(
                temporary.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                written = CorpusFiles.Sha256Of(readBack);
            }

            if (!string.Equals(written, intended, StringComparison.Ordinal))
            {
                throw new ArtifactException(
                    $"'{relativePath}' read back as {written} after being written as {intended}. "
                    + "The disk did not keep what it was given, and nothing was put in place.");
            }

            return new StagedArtifact(corpus, meetingId, kind, relativePath, temporary, held, written);
        }
        catch
        {
            held?.Dispose();
            Delete(temporary);
            throw;
        }
    }

    public Artifact Commit(UtcTimestamp now) => CommitAll(now, this)[0];

    internal static IReadOnlyList<Artifact> CommitAll(UtcTimestamp now, params StagedArtifact[] staged)
    {
        var recorded = new Artifact?[staged.Length];
        for (var i = 0; i < staged.Length; i++)
        {
            recorded[i] = staged[i].Refusals();
        }

        var superseded = staged.Length > 1 ? VacateAll(staged) : [];

        foreach (var one in staged)
        {
            one.Move();
        }

        // Every file of the set is in place, so the copies moved aside are garbage. A crash here
        // leaves them on disk with their destination back, which is what lets a sweep take them.
        foreach (var old in superseded)
        {
            Delete(old);
        }

        var artifacts = new Artifact[staged.Length];
        for (var i = 0; i < staged.Length; i++)
        {
            artifacts[i] = staged[i].Record(recorded[i], now);
        }

        staged[0]._corpus.SaveChanges();
        return artifacts;
    }

    private static IReadOnlyList<FileInfo> VacateAll(StagedArtifact[] staged)
    {
        var emptied = new List<(FileInfo Aside, FileInfo Destination)>(staged.Length);

        try
        {
            foreach (var one in staged)
            {
                if (one.Vacate() is { } moved)
                {
                    emptied.Add(moved);
                }
            }
        }
        catch
        {
            for (var i = emptied.Count - 1; i >= 0; i--)
            {
                try
                {
                    File.Move(emptied[i].Aside.FullName, emptied[i].Destination.FullName);
                }
                catch (Exception unrecoverable) when (unrecoverable is IOException or UnauthorizedAccessException)
                {
                    // The refusal already on its way out is the one worth reporting.
                }
            }

            throw;
        }

        return [.. emptied.Select(moved => moved.Aside)];
    }

    private (FileInfo Aside, FileInfo Destination)? Vacate()
    {
        if (!_kind.MayBeReplaced())
        {
            return null;
        }

        var destination = CorpusFiles.Locate(_corpus.Root, _relativePath);
        if (!StillThere(destination))
        {
            return null;
        }

        var aside = CorpusFiles.SupersededBeside(destination);
        File.Move(destination.FullName, aside.FullName);
        return (aside, destination);
    }

    // A source (deepgram.json, audio) is never rewritten: not over a file that is there, and not over
    // a row recording different bytes whose file has gone missing.
    private Artifact? Refusals()
    {
        var artifact = _corpus.Artifacts.FirstOrDefault(
            row => row.MeetingId == _meetingId && row.RelativePath == _relativePath);

        if (_kind.MayBeReplaced())
        {
            return artifact;
        }

        if (StillThere(CorpusFiles.Locate(_corpus.Root, _relativePath)))
        {
            throw AlreadyThere();
        }

        if (artifact is not null && !string.Equals(artifact.Sha256, _sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArtifactException(
                $"'{_relativePath}' is this meeting's {_kind} and this corpus already records different "
                + $"bytes there - {artifact.Sha256[..12]}… and not {_sha256[..12]}…. A {_kind} is never "
                + "rewritten, and the file having gone missing does not make these the bytes that were "
                + "paid for. Put the original back with `restore`, or file this one onto a meeting of "
                + "its own.");
        }

        return artifact;
    }

    private void Move()
    {
        var destination = CorpusFiles.Locate(_corpus.Root, _relativePath);
        var replaceable = _kind.MayBeReplaced();

        _held?.Dispose();
        _held = null;

        try
        {
            File.Move(_temporary!.FullName, destination.FullName, overwrite: replaceable);
        }
        catch (IOException) when (!replaceable && StillThere(destination))
        {
            // A source that appeared between Refusals and here is still not overwritten.
            throw AlreadyThere();
        }

        _temporary = null;
    }

    private Artifact Record(Artifact? artifact, UtcTimestamp now)
    {
        if (artifact is null)
        {
            artifact = new Artifact
            {
                Id = Guid.NewGuid(),
                MeetingId = _meetingId,
                Kind = _kind,
                Origin = _kind.OriginOf(),
                RelativePath = _relativePath,
                ByteSize = _byteSize,
                Sha256 = _sha256,
                ConfirmedAt = now,
            };
            _corpus.Artifacts.Add(artifact);
        }
        else
        {
            artifact.ByteSize = _byteSize;
            artifact.Sha256 = _sha256;
            artifact.ConfirmedAt = now;
        }

        return artifact;
    }

    private ArtifactException AlreadyThere() =>
        new($"'{_relativePath}' is already there and a {_kind} is never rewritten. Writing it "
            + "again would destroy the only copy of something that cannot be obtained a "
            + "second time.");

    public void Dispose()
    {
        _held?.Dispose();
        _held = null;

        if (_temporary is { } temporary)
        {
            _temporary = null;
            Delete(temporary);
        }
    }

    private static bool StillThere(FileInfo file)
    {
        file.Refresh();
        return file.Exists;
    }

    private static void Delete(FileInfo file)
    {
        try
        {
            file.Refresh();
            if (file.Exists)
            {
                // A copy set aside keeps the read-only bit a backup medium or policy put on the
                // destination, and File.Delete refuses it.
                file.IsReadOnly = false;
                File.Delete(file.FullName);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What is left is an unfinished write or a superseded copy, which a sweep takes.
        }
    }

    private sealed class HashingStream(Stream inner) : Stream
    {
        private readonly IncrementalHash _digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public string Hex() => Convert.ToHexStringLower(_digest.GetCurrentHash());

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(new ReadOnlySpan<byte>(buffer, offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            _digest.AppendData(buffer);
        }

        public override void WriteByte(byte value) => Write([value]);

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        // The inner file stream is the caller's: closing it here would put the flush to disk before
        // the hash is asked for.
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _digest.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
